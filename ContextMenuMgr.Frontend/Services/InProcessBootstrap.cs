#if CONTEXTMENUMGR_IN_PROCESS
using System.IO;
using System.ComponentModel;
using System.Security;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Services;

internal static class InProcessBootstrap
{
    private static readonly Lock Gate = new();
    private static PortableInteractiveUser? _user;
    private static string? _verifiedDataRootPath;
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
    private static ProbeHostCacheService? _probeHostCache;
#endif

    public static PortableInteractiveUser User
    {
        get { lock (Gate) return _user ?? throw new InvalidOperationException("The local Portable startup checks have not completed."); }
    }

#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
    public static ProbeHostCacheService? ProbeHostCache
    {
        get { lock (Gate) return _probeHostCache; }
    }

#endif

    public static void InitializeProbeHostCache()
    {
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
        lock (Gate)
        {
            try
            {
                _probeHostCache ??= ProbeHostCacheService.FromEmbeddedResources(_verifiedDataRootPath ?? RuntimePaths.DataDirectory, _user
                    ?? throw new InvalidOperationException("Portable user identity is not initialized."));
                _probeHostCache.Initialize();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException
                or InvalidOperationException or SecurityException or Win32Exception or NotSupportedException or ArgumentException)
            {
                FrontendDebugLog.Warning("ProbeHostCache", $"Embedded ProbeHost cache initialization failed; ordinary menu management remains available: {ex.Message}");
            }
        }
#endif
    }

    public static bool TryPrepare(Func<bool> confirmServiceStop, Func<Exception, bool> retryServiceStop,
        Func<int, bool> confirmApprovalConversion)
    {
        try
        {
            lock (Gate)
            {
                if (_user is not null) return true;
                if (!RuntimeHosting.IsInProcess || RuntimePaths.PackageKind != RuntimePackageKind.Portable)
                    throw new InvalidOperationException("The local Portable startup checks require the dedicated In-process build.");

                _verifiedDataRootPath = VerifyDataRoot();
                _user = PortableInteractiveUser.Resolve();
                var machineGuid = RuntimeIdentityFingerprint.ReadMachineGuid();
                if (string.IsNullOrWhiteSpace(machineGuid))
                    throw new InvalidOperationException("The Windows machine identity could not be verified. Portable will not inspect or migrate persistent state.");
                var hostFingerprint = RuntimeIdentityFingerprint.Compute(machineGuid, _user.Context.Sid);
                using var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
                if (currentProcess.ProcessName.Equals("ContextMenuManagerPlus", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Use the Portable executable name ContextMenuManagerPlus.Portable.exe. Old services can terminate processes named ContextMenuManagerPlus.exe.");
                if (!PortableServiceTransition.Prepare(confirmServiceStop, retryServiceStop))
                {
                    _user.Dispose();
                    _user = null;
                    return false;
                }

                var dataInspection = PortableLegacyDataInspector.Inspect(_verifiedDataRootPath, hostFingerprint);
                if (dataInspection.BlocksWritableStartup)
                    throw new InvalidOperationException(dataInspection.HasStartupTransaction
                        ? "Portable found an unfinished legacy startup transaction in Data. Recover it before opening writable Data."
                        : $"Portable could not verify its Data files. {string.Join(" ", dataInspection.Issues)}");

                if (PortableApprovalMigration.IsRequired(dataInspection))
                {
                    PortableApprovalMigration.VerifyDetachedWriters(_verifiedDataRootPath);
                    if (!confirmApprovalConversion(dataInspection.PendingClassicApprovals))
                    {
                        _user.Dispose();
                        _user = null;
                        return false;
                    }
                    // The existing lifecycle mutex coordinates rechecking with
                    // bootstrap operations used by released Service hosts.
                    using var lifecycle = ServiceLifecycleLease.Acquire(TimeSpan.FromSeconds(2));
                    PortableServiceStartup.EnsureStoppedForPortable();
                    PortableApprovalMigration.VerifyDetachedWriters(_verifiedDataRootPath);
                    PortableApprovalMigration.RecoverInterrupted(_verifiedDataRootPath, hostFingerprint);
                    var user = _user;
                    var dataRoot = _verifiedDataRootPath;
                    using var budget = new CancellationTokenSource(TimeSpan.FromSeconds(60));
                    Task.Run(() => ConvertDetachedApprovalsAsync(dataRoot, hostFingerprint, dataInspection, user, budget.Token))
                        .GetAwaiter().GetResult();
                }
                else
                {
                    PortableServiceStartup.EnsureStoppedForPortable();
                    PortableApprovalMigration.RecoverInterrupted(_verifiedDataRootPath, hostFingerprint);
                }
                PortableServiceStartup.EnsureStoppedForPortable();
                return true;
            }
        }
        catch
        {
            _user?.Dispose();
            _user = null;
            throw;
        }
    }

    private static async Task ConvertDetachedApprovalsAsync(string dataRoot, string fingerprint,
        PortableLegacyDataInspection inspection, PortableInteractiveUser user, CancellationToken cancellationToken)
    {
        var logger = new FileLogger(Path.Combine(dataRoot, "Logs", "backend.log"));
        var identity = new RuntimeHostIdentityProvider(logger, () => user.TryGetContext()?.Sid);
        var state = new ContextMenuStateStore(Path.Combine(dataRoot, "context-menu-state.json"), logger, identity);
        var catalog = new ContextMenuRegistryCatalog(logger, state,
            new RegistryBackupService(Path.Combine(dataRoot, "DeletedBackups"), logger, identity),
            new BackendProtectionSettingsStore(Path.Combine(dataRoot, "backend-protection-settings.json"), logger),
            new WindowsRegistryProtectionTargetAccessor(), tryOpenFrontendClassesRoot: user.TryOpenClassesRoot,
            useFrontendClassesRootForMetadata: true);
        var context = user.TryGetContext() ?? throw new InvalidOperationException("The verified interactive user is no longer available.");
        try
        {
            if (catalog.HasContinuousProtectionAcl(context))
                await logger.LogAsync("Legacy continuous registry protection remains. Its ACLs were preserved. Affected operations will report the protected registry root.", cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException or Win32Exception)
        {
            await logger.LogAsync(RuntimeLogLevel.Warning, $"Legacy protection could not be verified: {ex.Message}", cancellationToken);
        }
        var result = await PortableApprovalMigration.ConvertDetachedAsync(dataRoot, fingerprint, inspection, catalog, context, cancellationToken);
        await logger.LogAsync($"PortableApprovalMigration: Converted={result.Converted}, Unresolved={result.Unresolved}.", CancellationToken.None);
    }

    public static void Release()
    {
        lock (Gate)
        {
            _user?.Dispose();
            _user = null;
        }
    }

    private static string VerifyDataRoot()
    {
        var root = Path.GetFullPath(RuntimePaths.DataDirectory);
        var applicationData = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "Data"));
        if (!string.Equals(root, applicationData, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Portable data must remain inside the application Data directory.");
        var directory = new DirectoryInfo(root);
        if (directory.Exists && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
        {
            var persistentTarget = PortableDataOwnershipPolicy.ResolveScoopPersistenceTarget(root);
            if (persistentTarget is null)
                throw new InvalidOperationException("The application Data reparse point is not the matching Scoop package's persistent Data directory.");
            return persistentTarget;
        }
        return root;
    }

}
#endif
