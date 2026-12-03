using static ContextMenuMgr.Backend.Services.EnhanceMenuDictionary;
using ContextMenuMgr.Contracts;
using Microsoft.Win32;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Globalization;
using System.Text;
using System.Xml.Linq;
using System.Text.RegularExpressions;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;

namespace ContextMenuMgr.Backend.Services;

/// <summary>
/// Represents the context Menu Registry Catalog.
/// </summary>
public sealed class ContextMenuRegistryCatalog
{
    internal const string Windows11MonitoredRootPath = @"PackagedCom\Windows11ContextMenu";
    internal const string RegularBaselineMarkerId = "internal:baseline:regular:v1";
    internal const string WpsOfficeBaselineMarkerId = "internal:baseline:wps-office:v1";
    internal const string WpsOfficeDocumentIconSyntheticId = "special:wps-office-icon:document-icons";
    private const string BaselineMarkerSourceRootPath = "internal:baseline";
    private const string RecycleBinPinToHomeId = "special:recyclebin:pintohome";
    private const string RecycleBinPinToHomeRegistryPath = @"HKEY_CLASSES_ROOT\Folder\shell\pintohome";
    private const string RecycleBinPinToHomeSourceRootPath = @"Folder\shell";
    private const string RecycleBinParsingNameExclusion = @"System.ParsingName:<>""::{645FF040-5081-101B-9F08-00AA002F954E}""";
    private const string LegacyGlobalShellExtensionsBlockedPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Shell Extensions\Blocked";
    private static readonly string[] ContextMenuSubRootRelativePaths =
    [
        "shell",
        @"shellex\ContextMenuHandlers",
        @"shellex\-ContextMenuHandlers"
    ];

    private static readonly RegistryRootDescriptor[] MonitoredRoots =
    [
        new(ContextMenuCategory.AllFileSystemObjects, @"AllFilesystemObjects\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.AllFileSystemObjects, @"AllFilesystemObjects\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.AllFileSystemObjects, @"AllFilesystemObjects\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"AllFilesystemObjects\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.File, @"*\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.File, @"*\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.File, @"*\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"*\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Folder, @"Folder\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Folder, @"Folder\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Folder, @"Folder\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"Folder\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Directory, @"Directory\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Directory, @"Directory\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Directory, @"Directory\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"Directory\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.DirectoryBackground, @"Directory\Background\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.DirectoryBackground, @"Directory\Background\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.DirectoryBackground, @"Directory\Background\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"Directory\Background\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.DesktopBackground, @"DesktopBackground\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.DesktopBackground, @"DesktopBackground\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.DesktopBackground, @"DesktopBackground\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"DesktopBackground\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Drive, @"Drive\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Drive, @"Drive\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Drive, @"Drive\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"Drive\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Library, @"LibraryFolder\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Library, @"LibraryFolder\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Library, @"LibraryFolder\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"LibraryFolder\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Library, @"LibraryFolder\Background\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Library, @"LibraryFolder\Background\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Library, @"LibraryFolder\Background\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"LibraryFolder\Background\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Library, @"UserLibraryFolder\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Library, @"UserLibraryFolder\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Library, @"UserLibraryFolder\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"UserLibraryFolder\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.Computer, @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.Computer, @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.Computer, @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.RecycleBin, @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shell", ContextMenuEntryKind.ShellVerb),
        new(ContextMenuCategory.RecycleBin, @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shellex\ContextMenuHandlers", ContextMenuEntryKind.ShellExtension),
        new(ContextMenuCategory.RecycleBin, @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shellex\-ContextMenuHandlers", ContextMenuEntryKind.ShellExtension, @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shellex\ContextMenuHandlers", true),
        new(ContextMenuCategory.RecycleBin, @"CLSID\{645FF040-5081-101B-9F08-00AA002F954E}\shellex\PropertySheetHandlers", ContextMenuEntryKind.ShellExtension)
    ];

    private static readonly HashSet<string> MonitoredStableRootPaths = MonitoredRoots
        .Select(static root => root.StableRelativePath)
        .ToHashSet(StringComparer.OrdinalIgnoreCase);

    private readonly FileLogger _logger;
    private readonly ContextMenuStateStore _stateStore;
    private readonly RegistryBackupService _backupService;
    private readonly IRegistryProtectionSettingsStore _protectionSettingsStore;
    private readonly IRegistryProtectionTargetAccessor _registryProtectionTargetAccessor;
    private readonly Windows11ContextMenuCatalog _windows11Catalog;
    private readonly OfficeSuiteCoexistenceDetector _officeCoexistenceDetector;
    private readonly RecycleBinPinToStartMutation _recycleBinPinToStart;
    private readonly TryOpenFrontendClassesRoot? _tryOpenFrontendClassesRoot;
    private readonly bool _useFrontendClassesRootForMetadata;
    private readonly Func<string?>? _getPortableUserSid;
    private readonly SemaphoreSlim _persistentStateGate = new(1, 1);
    private readonly AsyncLocal<int> _persistentStateGateDepth = new();
    private readonly SemaphoreSlim _registryProtectionTransitionGate = new(1, 1);

    internal event Action<BackendUserContext?, IReadOnlyList<ContextMenuEntry>>? VerifiedSwitchCommitted;

    /// <summary>
    /// Initializes a new instance of the <see cref="ContextMenuRegistryCatalog"/> class.
    /// </summary>
    public ContextMenuRegistryCatalog(
        FileLogger logger,
        ContextMenuStateStore stateStore,
        RegistryBackupService backupService,
        BackendProtectionSettingsStore protectionSettingsStore)
        : this(
            logger,
            stateStore,
            backupService,
            protectionSettingsStore,
            new WindowsRegistryProtectionTargetAccessor())
    {
    }

    internal ContextMenuRegistryCatalog(
        FileLogger logger,
        ContextMenuStateStore stateStore,
        RegistryBackupService backupService,
        IRegistryProtectionSettingsStore protectionSettingsStore,
        IRegistryProtectionTargetAccessor registryProtectionTargetAccessor,
        Windows11ContextMenuCatalog? windows11Catalog = null,
        IRecycleBinPinToStartRegistry? recycleBinPinToStartRegistry = null,
        TryOpenFrontendClassesRoot? tryOpenFrontendClassesRoot = null,
        bool useFrontendClassesRootForMetadata = false,
        Func<string?>? getPortableUserSid = null)
    {
        _logger = logger;
        _stateStore = stateStore;
        _backupService = backupService;
        _protectionSettingsStore = protectionSettingsStore;
        _registryProtectionTargetAccessor = registryProtectionTargetAccessor;
        _tryOpenFrontendClassesRoot = tryOpenFrontendClassesRoot;
        _useFrontendClassesRootForMetadata = useFrontendClassesRootForMetadata;
        _getPortableUserSid = getPortableUserSid;
        _windows11Catalog = windows11Catalog ?? new Windows11ContextMenuCatalog(logger, null,
            tryOpenFrontendClassesRoot, useFrontendClassesRootForMetadata);
        _officeCoexistenceDetector = new OfficeSuiteCoexistenceDetector(logger);
        _recycleBinPinToStart = new RecycleBinPinToStartMutation(recycleBinPinToStartRegistry ?? new WindowsRecycleBinPinToStartRegistry());
    }

    /// <summary>
    /// Gets snapshot Async.
    /// </summary>
    public async Task<IReadOnlyList<ContextMenuEntry>> GetSnapshotAsync(CancellationToken cancellationToken = default, BackendUserContext? userContext = null)
    {
        return await RunPersistentStateOperationAsync(
            async () => await BuildSnapshotAsync(
                await EnumerateActualEntriesAsync(cancellationToken, userContext),
                static state => MonitoredStableRootPaths.Contains(state.SourceRootPath)
                                || state.IsWindows11ContextMenu,
                persistDiscoveredStates: true,
                persistSnapshotUpdates: true,
                RegularBaselineMarkerId,
                allowBaselineInitialization: userContext is not null,
                cancellationToken),
            cancellationToken);
    }

    private async Task<IReadOnlyList<ContextMenuEntry>> GetClassicSnapshotAsync(
        CancellationToken cancellationToken, BackendUserContext? userContext, bool persistUpdates = false)
        => await BuildSnapshotAsync(
            await EnumerateActualEntriesAsync(cancellationToken, userContext, includeWindows11: false),
            static state => MonitoredStableRootPaths.Contains(state.SourceRootPath) && !state.IsWindows11ContextMenu,
            persistDiscoveredStates: false,
            persistSnapshotUpdates: persistUpdates,
            RegularBaselineMarkerId,
            allowBaselineInitialization: false,
            cancellationToken);

    public Task<PipeResponse> GetContextMenuItemStateAsync(
        string itemId, ContextMenuEntry original, CancellationToken cancellationToken, BackendUserContext? userContext)
        => RunPersistentStateOperationAsync(async () =>
        {
            if (!string.Equals(itemId, original.Id, StringComparison.OrdinalIgnoreCase))
                return CreateFailure("The requested item identity does not match its source.");
            if (userContext is null) return CreateFailure("The authenticated user is unavailable.", original);
            using var frontendHive = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
            if (frontendHive is null) return CreateFailure("The frontend user's registry hive is not loaded.", original);

            if (string.Equals(itemId, RecycleBinPinToHomeId, StringComparison.OrdinalIgnoreCase))
            {
                var special = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                    .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
                return new PipeResponse { Success = true, Item = special, Message = "Item state loaded." };
            }

            if (string.Equals(itemId, RecycleBinPinToStartMutation.Id, StringComparison.OrdinalIgnoreCase))
            {
                var states = await _stateStore.LoadAsync(cancellationToken);
                var special = TryCreateRecycleBinPinToStartEntry(userContext, states.GetValueOrDefault(itemId));
                return new PipeResponse { Success = true, Item = special,
                    Message = special is null ? "The frontend user or machine registration is unavailable." : "Item state loaded." };
            }

            if (original.IsWindows11ContextMenu)
            {
                var win11 = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                    .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
                return new PipeResponse { Success = true, Item = win11, Message = win11 is null ? "The original item is missing." : "Item state loaded." };
            }

            if (original.EntryKind is not (ContextMenuEntryKind.ShellVerb or ContextMenuEntryKind.ShellExtension)
                || string.IsNullOrWhiteSpace(original.BackendRegistryPath))
                return CreateFailure("The requested classic item has no physical source.");

            if (original.BackendRegistryPath.StartsWith("HKEY_USERS\\", StringComparison.OrdinalIgnoreCase)
                && (userContext is null || !original.BackendRegistryPath.StartsWith($"HKEY_USERS\\{userContext.Sid}\\", StringComparison.OrdinalIgnoreCase)))
                return CreateFailure("The selected source does not belong to the authenticated user.", original);
            var candidates = await FindEntriesByIdAsync(itemId, cancellationToken, userContext);
            var sourcePrefix = GetSourceHivePrefix(original.BackendRegistryPath);
            var sourceCandidates = candidates.Where(entry =>
                string.Equals(GetSourceHivePrefix(entry.BackendRegistryPath), sourcePrefix, StringComparison.OrdinalIgnoreCase)
                && entry.EntryKind == original.EntryKind
                && (original.EntryKind != ContextMenuEntryKind.ShellVerb
                    || string.Equals(entry.BackendRegistryPath, original.BackendRegistryPath, StringComparison.OrdinalIgnoreCase))
                && (original.EntryKind != ContextMenuEntryKind.ShellExtension
                    || string.Equals(entry.HandlerClsid, original.HandlerClsid, StringComparison.OrdinalIgnoreCase)))
                .ToArray();
            if (sourceCandidates.Length == 0)
                return MenuDiscoveryCoverage.IsClassicComplete && userContext is not null && !original.IsDeleted
                    ? new PipeResponse { Success = false, ErrorCode = PipeErrorCodes.MenuItemRemoved,
                        RemovedItemIds = [itemId], Message = "The original physical registry source no longer exists." }
                    : CreateFailure("The original source could not be verified.", original);

            var projection = await BuildSnapshotAsync(sourceCandidates,
                state => string.Equals(state.Id, itemId, StringComparison.OrdinalIgnoreCase),
                persistDiscoveredStates: false, persistSnapshotUpdates: false,
                baselineMarkerId: null, allowBaselineInitialization: false, cancellationToken);
            return new PipeResponse { Success = true,
                Item = projection.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase)),
                Message = "Item state loaded." };
        }, cancellationToken);

    private static string GetSourceHivePrefix(string path)
    {
        var parts = path.Split('\\');
        return parts.Length > 1 && parts[0].Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase)
            ? $"{parts[0]}\\{parts[1]}"
            : parts[0];
    }

    /// <summary>
    /// Returns the number of persisted, non-deleted states that would normally be
    /// enumerated by <see cref="GetSnapshotAsync"/>. The monitor uses this as the
    /// expected baseline size to decide whether an interactive-session snapshot is
    /// complete before rebuilding its runtime baseline.
    /// </summary>
    public async Task<int> GetPersistedActiveStateCountAsync(CancellationToken cancellationToken = default)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        return states.Values.Count(static state =>
            !state.IsDeleted
            && (MonitoredStableRootPaths.Contains(state.SourceRootPath) || state.IsWindows11ContextMenu));
    }

    public async Task<InterceptionSettings> GetInterceptionSettingsAsync(CancellationToken token)
        => (await _protectionSettingsStore.LoadAsync(token)).Interception
            ?? throw new InvalidDataException("Interception settings are invalid.");

    public async Task<InterceptionSettings> SetInterceptionSettingAsync(string name, bool enabled, CancellationToken token)
    {
        // Share the ACL preference transition gate: both operations update the same file.
        await _registryProtectionTransitionGate.WaitAsync(token);
        try
        {
            var settings = await _protectionSettingsStore.LoadAsync(token);
            var current = settings.Interception ?? throw new InvalidDataException("Interception settings are invalid.");
            settings.Interception = name switch
            {
                nameof(InterceptionSettings.NewMenuItems) => current with { NewMenuItems = enabled },
                nameof(InterceptionSettings.OpenWith) => current with { OpenWith = enabled },
                nameof(InterceptionSettings.WpsOpenWith) => current with { WpsOpenWith = enabled },
                _ => throw new ArgumentException("Unknown interception setting.", nameof(name))
            };
            await _protectionSettingsStore.SaveAsync(settings, token);
            var observed = await GetInterceptionSettingsAsync(token);
            if (observed != settings.Interception) throw new IOException("Interception settings verification failed.");
            _logger.LogFireAndForget($"InterceptionSettingChanged: Name={name}, Enabled={enabled}.");
            return observed;
        }
        finally { _registryProtectionTransitionGate.Release(); }
    }

    public async Task<IReadOnlyList<ContextMenuEntry>> GetWpsOfficePendingApprovalsAsync(
        CancellationToken cancellationToken = default,
        BackendUserContext? userContext = null)
    {
        if (userContext is null)
        {
            MenuDiscoveryCoverage.MarkIncomplete();
            return [];
        }

        return await RunPersistentStateOperationAsync(async () =>
        {
            if (!(await GetInterceptionSettingsAsync(cancellationToken)).WpsOpenWith) return [];
            var entries = _officeCoexistenceDetector.DetectSyntheticEntries(userContext);
            return await BuildSnapshotAsync(
                entries,
                static state => IsWpsOfficeSyntheticSource(state.SourceRootPath),
                persistDiscoveredStates: true,
                persistSnapshotUpdates: true,
                WpsOfficeBaselineMarkerId,
                allowBaselineInitialization: true,
                cancellationToken);
        }, cancellationToken);
    }

    private async Task<T> RunPersistentStateOperationAsync<T>(
        Func<Task<T>> operation,
        CancellationToken cancellationToken)
    {
        if (_persistentStateGateDepth.Value > 0)
        {
            _persistentStateGateDepth.Value++;
            try
            {
                return await operation();
            }
            finally
            {
                _persistentStateGateDepth.Value--;
            }
        }

        await _persistentStateGate.WaitAsync(cancellationToken);
        _persistentStateGateDepth.Value = 1;
        try
        {
            return await operation();
        }
        finally
        {
            _persistentStateGateDepth.Value = 0;
            _persistentStateGate.Release();
        }
    }

    private async Task RunPersistentStateOperationAsync(
        Func<Task> operation,
        CancellationToken cancellationToken)
    {
        await RunPersistentStateOperationAsync(async () =>
        {
            await operation();
            return true;
        }, cancellationToken);
    }

    internal async Task<IReadOnlyList<ContextMenuEntry>> GetReadOnlySnapshotAsync(
        CancellationToken cancellationToken = default,
        BackendUserContext? userContext = null)
    {
        return await BuildSnapshotAsync(
            await EnumerateActualEntriesAsync(cancellationToken, userContext),
            static state => MonitoredStableRootPaths.Contains(state.SourceRootPath) || state.IsWindows11ContextMenu,
            persistDiscoveredStates: false,
            persistSnapshotUpdates: false,
            RegularBaselineMarkerId,
            allowBaselineInitialization: false,
            cancellationToken);
    }

    internal bool HasContinuousProtectionAcl(BackendUserContext context)
    {
        if (!TryValidateRegistryProtectionUserContext(context, out var problem))
            throw new InvalidOperationException(problem);
        var roots = MonitoredRoots.Select(static root => root.StableRelativePath).Distinct(StringComparer.OrdinalIgnoreCase);
        return CreateRegistryProtectionTargets(roots, context.Sid).Any(target =>
        {
            var observation = _registryProtectionTargetAccessor.Observe(target);
            return observation.Exists && observation.AclState?.State != RegistryProtectionObservedState.Disabled;
        });
    }

    internal async Task<bool> TryResolvePortableApprovalAsync(PersistedContextMenuState state,
        BackendUserContext context, CancellationToken cancellationToken)
    {
        if (!state.IsPendingApproval) return false;
        if (state.IsDeleted)
            return _backupService.IsCurrentHostBackupPath(state.BackupFilePath)
                && File.Exists(state.BackupFilePath)
                && IsAuthenticatedClassesPath(state.BackendRegistryPath, context);

        if (IsWpsOfficeSyntheticId(state.Id) && IsWpsOfficeSyntheticSource(state.SourceRootPath))
            return _officeCoexistenceDetector.DetectSyntheticEntries(context)
                .Any(entry => string.Equals(entry.Id, state.Id, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(entry.BackendRegistryPath, state.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));

        if (!state.IsWindows11ContextMenu && !IsAuthenticatedClassesPath(state.BackendRegistryPath, context))
            return false;
        var candidates = state.IsWindows11ContextMenu
            ? await GetWindows11SnapshotAsync(cancellationToken, context)
            : await FindEntriesByIdAsync(state.Id, cancellationToken, context);
        var matching = candidates.Where(entry => entry.IsPresentInRegistry && entry.CanToggle
            && string.Equals(entry.Id, state.Id, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.BackendRegistryPath, state.BackendRegistryPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.RegistryPath, state.RegistryPath, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.SourceRootPath, state.SourceRootPath, StringComparison.OrdinalIgnoreCase)
            && entry.EntryKind == state.EntryKind
            && string.Equals(entry.HandlerClsid, state.HandlerClsid, StringComparison.OrdinalIgnoreCase)
            && string.Equals(entry.CommandText, state.CommandText, StringComparison.Ordinal)).Take(2).ToArray();
        if (matching.Length != 1) return false;
        var actual = matching[0];
        if (state.IsWindows11ContextMenu && actual.Windows11SourceKind != state.Windows11SourceKind) return false;
        if (!state.IsWindows11ContextMenu)
        {
            if (candidates.Count != 1) return false;
            var provenance = FindShellVerbProvenance(state, actual.BackendRegistryPath);
            if (provenance is not null)
            {
                using var key = OpenRegistryKey(actual.BackendRegistryPath, writable: false);
                if (key is null || provenance.GenerationFingerprint != ShellVerbVisibility.ComputeGenerationFingerprint(key))
                    return false;
            }
            else if (actual.EntryKind == ContextMenuEntryKind.ShellVerb && string.IsNullOrWhiteSpace(actual.CommandText))
                return false;
        }
        state.DesiredEnabled = actual.IsEnabled;
        state.ObservedEnabled = actual.IsEnabled;
        return true;
    }

    /// <summary>
    /// Gets scene Snapshot Async.
    /// </summary>
    public async Task<IReadOnlyList<ContextMenuEntry>> GetSceneSnapshotAsync(
        ContextMenuSceneKind sceneKind,
        string? scopeValue,
        CancellationToken cancellationToken = default,
        BackendUserContext? userContext = null)
    {
        var roots = GetSceneRoots(sceneKind, scopeValue, userContext).ToArray();
        if (roots.Length == 0)
        {
            await LogCustomExtensionSceneDiagnosticsAsync(sceneKind, scopeValue, userContext, roots, [], cancellationToken);
            return [];
        }

        var includedRootPaths = roots
            .Select(static root => root.StableRelativePath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var snapshot = await BuildSnapshotAsync(
            EnumerateEntries(roots, userContext),
            state => includedRootPaths.Contains(state.SourceRootPath),
            persistDiscoveredStates: false,
            persistSnapshotUpdates: false,
            baselineMarkerId: null,
            allowBaselineInitialization: false,
            cancellationToken);

        await LogCustomExtensionSceneDiagnosticsAsync(sceneKind, scopeValue, userContext, roots, snapshot, cancellationToken);

        return snapshot
            .Select(static entry => entry with
            {
                IsPendingApproval = false,
                DetectedChangeKind = ContextMenuChangeKind.None,
                DetectedChangeDetails = null,
                HasConsistencyIssue = false,
                ConsistencyIssue = null
            })
            .ToArray();
    }

    public async Task<IReadOnlyList<ContextMenuEntry>> FindRelatedFileTypeMenuItemsAsync(
        FileTypeBatchQuery query,
        CancellationToken cancellationToken = default,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => FindRelatedFileTypeMenuItemsCoreAsync(query, cancellationToken, userContext),
            cancellationToken);

    private async Task<IReadOnlyList<ContextMenuEntry>> FindRelatedFileTypeMenuItemsCoreAsync(
        FileTypeBatchQuery query,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        if (userContext is null || string.IsNullOrWhiteSpace(query.SourceBackendRegistryPath)
            || !IsAuthenticatedFileTypeBatchSource(query.SourceBackendRegistryPath, userContext))
            return [];
        var roots = CreateRelatedFileTypeRoots(userContext).ToArray();
        if (roots.Length == 0) return [];
        var states = await _stateStore.LoadAsync(cancellationToken);
        var source = (await FindEntriesByIdAsync(query.SourceItemId, cancellationToken, userContext))
            .FirstOrDefault(entry => string.Equals(entry.BackendRegistryPath,
                query.SourceBackendRegistryPath, StringComparison.OrdinalIgnoreCase))
            ?? states.Values.FirstOrDefault(state => state.IsDeleted
                && string.Equals(state.BackendRegistryPath, query.SourceBackendRegistryPath,
                    StringComparison.OrdinalIgnoreCase))?.ToDeletedEntry();
        if (source is null || source.EntryKind != query.EntryKind || source.Category != ContextMenuCategory.File
            || !IsSupportedFileTypeBatchRoot(source.SourceRootPath))
            return [];

        // This is an on-demand physical inventory. The general snapshot merges by
        // logical Id and would hide an HKLM/HKU pair at the same association root.
        var relatedActual = EnumerateEntries(roots, userContext)
            .Select(entry => (Entry: entry, Match: GetFileTypeBatchMatch(source, entry)))
            .Where(static pair => pair.Match != FileTypeBatchMatchKind.None)
            .Select(pair => pair.Entry with
            {
                Id = GetFileTypeBatchPhysicalId(pair.Entry.Id, pair.Entry.BackendRegistryPath),
                FileTypeBatchMatchKind = pair.Match,
                FileTypeBatchFingerprint = ReadFileTypeBatchFingerprint(pair.Entry.BackendRegistryPath),
                IsPendingApproval = false,
                DetectedChangeKind = ContextMenuChangeKind.None,
                DetectedChangeDetails = null,
                HasConsistencyIssue = false,
                ConsistencyIssue = null
            });

        var relatedDeleted = states.Values
            .Where(static state => state.IsDeleted && !string.IsNullOrWhiteSpace(state.BackupFilePath))
            .Where(state => IsSupportedFileTypeBatchRoot(state.SourceRootPath))
            .Where(state => IsAuthenticatedFileTypeBatchSource(state.BackendRegistryPath, userContext))
            .Select(static state => state.ToDeletedEntry())
            .Select(entry => (Entry: entry, Match: GetFileTypeBatchMatch(source, entry)))
            .Where(static pair => pair.Match != FileTypeBatchMatchKind.None)
            .Select(pair => pair.Entry with
            {
                FileTypeBatchMatchKind = pair.Match,
                IsPendingApproval = false,
                DetectedChangeKind = ContextMenuChangeKind.None,
                DetectedChangeDetails = null,
                HasConsistencyIssue = false,
                ConsistencyIssue = null
            });

        var related = relatedActual
            .Concat(relatedDeleted)
            .GroupBy(static entry => string.IsNullOrWhiteSpace(entry.BackendRegistryPath) ? entry.Id : entry.BackendRegistryPath, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.OrderBy(static entry => entry.IsDeleted ? 1 : 0).First())
            .OrderBy(static entry => entry.RegistryPath, StringComparer.OrdinalIgnoreCase)
            .ThenBy(static entry => entry.DisplayName, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();

        await _logger.LogAsync(
            $"RelatedFileTypeMenuItemsScan: EntryKind={source.EntryKind}, FrontendSid={DiagnosticLogFormatter.FormatSid(userContext)}, Exact={related.Count(static item => item.FileTypeBatchMatchKind == FileTypeBatchMatchKind.ExactAction)}, SameModule={related.Count(static item => item.FileTypeBatchMatchKind == FileTypeBatchMatchKind.SameModule)}, Candidates={related.Count(static item => item.FileTypeBatchMatchKind == FileTypeBatchMatchKind.RegistrationFamilyCandidate)}, ResultCount={related.Length}.",
            cancellationToken);

        return related;
    }

    public async Task<IReadOnlyList<ContextMenuEntry>> GetWindows11SnapshotAsync(
        CancellationToken cancellationToken = default,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(async () => _windows11Catalog.IsSupported
            ? await _windows11Catalog.EnumerateEntriesAsync(cancellationToken, userContext)
            : (IReadOnlyList<ContextMenuEntry>)[], cancellationToken);

    public async Task<PipeResponse> SetWindows11EnabledAsync(
        string targetId, bool enable, bool machineScope, Guid? operationId,
        BackendUserContext? userContext, CancellationToken cancellationToken, bool applicationScope = false)
        => await RunPersistentStateOperationAsync(async () =>
        {
            if (userContext is null || machineScope && !enable)
                return CreateFailure("Win11 menu switches require the authenticated frontend user and support only that user's scope.")
                    with { ClientOperationId = operationId };
            var timer = System.Diagnostics.Stopwatch.StartNew();
            var snapshot = await GetWindows11MutationSnapshotAsync(cancellationToken, userContext);
            var item = snapshot.FirstOrDefault(entry => entry.IsWindows11ContextMenu
                && (string.Equals(entry.Id, targetId, StringComparison.OrdinalIgnoreCase)
                    || entry.Windows11SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore
                       && string.Equals(entry.KeyName, targetId, StringComparison.OrdinalIgnoreCase)
                    || entry.Windows11SourceKind == Windows11ContextMenuSourceKind.PackagedCom
                       && Guid.TryParse(targetId, out var targetGuid)
                       && Guid.TryParse(entry.HandlerClsid, out var entryGuid) && entryGuid == targetGuid));
            if (item is null)
                return MenuDiscoveryCoverage.IsComplete
                    ? new PipeResponse { Success = false, ErrorCode = PipeErrorCodes.MenuItemRemoved, RemovedItemIds = [targetId],
                        Message = "The selected Win11 declaration has been removed.", ClientOperationId = operationId }
                    : CreateFailure("The selected Win11 declaration could not be verified.") with { ClientOperationId = operationId };
            _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                $"Win11TogglePlan: OperationId={operationId}, RequestedItemId={targetId}, ItemId={item.Id}, Sid={userContext.Sid}, Enable={enable}, Clsids=[{item.HandlerClsid}], Impact={System.Text.Json.JsonSerializer.Serialize(item.Windows11ClsidImpact)}, ExplorerValidated=False.");
            var response = await ApplyDesiredStateCoreAsync(item.Id, enable, cancellationToken,
                userContext, item, resolvedSnapshot: snapshot, userInitiated: true, restoreMachineBlock: machineScope, applicationScope: applicationScope);
            _logger.LogFireAndForget($"Win11ToggleCompleted: OperationId={operationId}, Success={response.Success}, ElapsedMs={timer.ElapsedMilliseconds}.");
            return response with { ClientOperationId = operationId };
        }, cancellationToken);

    private async Task<IReadOnlyList<ContextMenuEntry>> GetWindows11MutationSnapshotAsync(
        CancellationToken cancellationToken, BackendUserContext? userContext)
    {
        if (userContext is null) return [];
        var states = await _stateStore.LoadAsync(cancellationToken);
        // A first operation must still adopt every regular-menu source. Subsequent
        // Win11 changes must not rescan or prune unrelated classic registrations.
        if (!states.ContainsKey(RegularBaselineMarkerId))
            return await GetSnapshotAsync(cancellationToken, userContext);
        return await BuildSnapshotAsync(
            await _windows11Catalog.EnumerateForMutationAsync(cancellationToken, userContext),
            static state => state.IsWindows11ContextMenu,
            persistDiscoveredStates: true, persistSnapshotUpdates: true,
            RegularBaselineMarkerId, allowBaselineInitialization: false, cancellationToken);
    }

    internal Task<PipeResponse?> CreateRegistryWriteProtectionPreflightFailureAsync(
        string operationName,
        IEnumerable<string?> targetPaths,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
    {
        var targets = targetPaths
            .Where(static path => !string.IsNullOrWhiteSpace(path))
            .Select(static path => path!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var sid = userContext?.Sid ?? _getPortableUserSid?.Invoke();
        if (!string.IsNullOrWhiteSpace(sid))
        {
            try
            {
                _ = new SecurityIdentifier(sid);
            }
            catch (Exception ex)
            {
                return Task.FromResult<PipeResponse?>(CreateRegistryProtectionPreflightFailure(
                    operationName,
                    targets,
                    RegistryProtectionState.Unknown,
                    $"The interactive-user SID could not be validated: {ex.Message}"));
            }
        }

        var roots = MonitoredRoots
            .Select(static root => root.StableRelativePath)
            .Distinct(StringComparer.OrdinalIgnoreCase);
        var physicalPaths = ExpandRegistryProtectionPreflightPaths(targets, sid);
        if (!string.IsNullOrWhiteSpace(sid)
            && physicalPaths.Any(path => path.StartsWith(
                $@"HKEY_USERS\{sid}\Software\Classes\",
                StringComparison.OrdinalIgnoreCase)))
        {
            try
            {
                using var userHive = Registry.Users.OpenSubKey(sid, writable: false);
                if (userHive is null)
                {
                    return Task.FromResult<PipeResponse?>(CreateRegistryProtectionPreflightFailure(
                        operationName,
                        targets,
                        RegistryProtectionState.Unknown,
                        $"The authenticated user's registry hive {sid} is not loaded."));
                }
            }
            catch (Exception ex)
            {
                return Task.FromResult<PipeResponse?>(CreateRegistryProtectionPreflightFailure(
                    operationName,
                    targets,
                    RegistryProtectionState.Unknown,
                    $"The authenticated user's registry hive {sid} could not be opened: {ex.Message}"));
            }
        }

        var protectionTargets = roots.SelectMany(relativePath =>
        {
            var machineTarget = new RegistryProtectionTarget(
                RegistryHive.LocalMachine,
                $@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{relativePath}",
                $@"SOFTWARE\Classes\{relativePath}");
            if (string.IsNullOrWhiteSpace(sid))
            {
                return [machineTarget];
            }

            return new[]
            {
                machineTarget,
                new RegistryProtectionTarget(
                    RegistryHive.Users,
                    $@"HKEY_USERS\{sid}\Software\Classes\{relativePath}",
                    $@"{sid}\Software\Classes\{relativePath}")
            };
        });

        foreach (var target in protectionTargets)
        {
            if (!physicalPaths.Any(path => path.Equals(target.RegistryPath, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(target.RegistryPath + "\\", StringComparison.OrdinalIgnoreCase)))
                continue;

            RegistryProtectionObservation observation;
            try
            {
                observation = _registryProtectionTargetAccessor.Observe(target);
            }
            catch (Exception ex)
            {
                return Task.FromResult<PipeResponse?>(CreateRegistryProtectionPreflightFailure(
                    operationName,
                    targets,
                    RegistryProtectionState.Unknown,
                    $"The ACL for {target.RegistryPath} could not be observed: {ex.Message}"));
            }

            if (!observation.Exists)
            {
                continue;
            }

            var physicalState = observation.AclState?.State switch
            {
                RegistryProtectionObservedState.Disabled => RegistryProtectionState.Disabled,
                RegistryProtectionObservedState.Enabled => RegistryProtectionState.Enabled,
                RegistryProtectionObservedState.Partial => RegistryProtectionState.Partial,
                _ => RegistryProtectionState.Unknown
            };
            if (physicalState != RegistryProtectionState.Disabled)
            {
                return Task.FromResult<PipeResponse?>(CreateRegistryProtectionPreflightFailure(
                    operationName,
                    targets,
                    physicalState,
                    $"Registry protection is {physicalState.ToString().ToLowerInvariant()} on {target.RegistryPath}."));
            }
        }

        return Task.FromResult<PipeResponse?>(null);
    }

    private PipeResponse CreateRegistryProtectionPreflightFailure(
        string operationName,
        IReadOnlyList<string> targets,
        RegistryProtectionState physicalState,
        string reason)
    {
        _logger.LogFireAndForget(RuntimeLogLevel.Warning,
            $"RegistryWriteProtectionPreflightBlocked: Operation={operationName}, PhysicalState={physicalState}, Targets={string.Join(";", targets)}, Reason={reason}.");
        return new PipeResponse
        {
            Success = false,
            ErrorCode = PipeErrorCodes.RegistryWriteProtectionEnabled,
            RegistryProtectionEnabled = null,
            RegistryProtectionState = physicalState,
            Message = $"{reason} Open Settings to review or remove Registry Write Protection before changing this item."
        };
    }

    private static IReadOnlyList<string> ExpandRegistryProtectionPreflightPaths(
        IEnumerable<string> targetPaths,
        string? frontendSid)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawPath in targetPaths)
        {
            var path = rawPath.Trim().Replace('/', '\\').Trim('\\');
            if (path.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(@"HKLM\SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase)
                    ? @"HKEY_LOCAL_MACHINE\" + path[5..]
                    : path);
                continue;
            }

            if (path.StartsWith(@"HKEY_USERS\", StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(@"HKU\", StringComparison.OrdinalIgnoreCase))
            {
                var prefixLength = path.StartsWith("HKU\\", StringComparison.OrdinalIgnoreCase) ? 4 : 11;
                var userPath = path[prefixLength..];
                var classesMarker = @"\Software\Classes\";
                var markerIndex = userPath.IndexOf(classesMarker, StringComparison.OrdinalIgnoreCase);
                if (markerIndex > 0
                    && !string.IsNullOrWhiteSpace(frontendSid)
                    && string.Equals(userPath[..markerIndex], frontendSid, StringComparison.OrdinalIgnoreCase))
                {
                    result.Add(@"HKEY_USERS\" + userPath);
                }

                continue;
            }

            var relativePath = path;
            if (path.StartsWith(@"HKEY_CLASSES_ROOT\", StringComparison.OrdinalIgnoreCase))
            {
                relativePath = path[18..];
            }
            else if (path.StartsWith("HKCR\\", StringComparison.OrdinalIgnoreCase))
            {
                relativePath = path[5..];
            }
            else if (path.StartsWith(@"HKEY_CURRENT_USER\Software\Classes\", StringComparison.OrdinalIgnoreCase))
            {
                relativePath = path[@"HKEY_CURRENT_USER\Software\Classes\".Length..];
                if (!string.IsNullOrWhiteSpace(frontendSid))
                {
                    result.Add($@"HKEY_USERS\{frontendSid}\Software\Classes\{relativePath}");
                }

                continue;
            }
            else if (path.StartsWith("HKCU\\Software\\Classes\\", StringComparison.OrdinalIgnoreCase))
            {
                relativePath = path["HKCU\\Software\\Classes\\".Length..];
                if (!string.IsNullOrWhiteSpace(frontendSid))
                {
                    result.Add($@"HKEY_USERS\{frontendSid}\Software\Classes\{relativePath}");
                }

                continue;
            }
            else if (path.StartsWith("HKLM\\", StringComparison.OrdinalIgnoreCase)
                     || path.StartsWith(@"HKEY_LOCAL_MACHINE\", StringComparison.OrdinalIgnoreCase)
                     || path.StartsWith("HKCU\\", StringComparison.OrdinalIgnoreCase)
                     || path.StartsWith(@"HKEY_CURRENT_USER\", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (relativePath.Length == 0)
            {
                continue;
            }

            result.Add($@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{relativePath}");
            if (!string.IsNullOrWhiteSpace(frontendSid))
            {
                result.Add($@"HKEY_USERS\{frontendSid}\Software\Classes\{relativePath}");
            }
        }

        return result.ToArray();
    }

    private async Task<IReadOnlyList<ContextMenuEntry>> BuildSnapshotAsync(
        IEnumerable<ContextMenuEntry> actualEntriesSource,
        Func<PersistedContextMenuState, bool> includePersistedState,
        bool persistDiscoveredStates,
        bool persistSnapshotUpdates,
        string? baselineMarkerId,
        bool allowBaselineInitialization,
        CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        // A snapshot only has an established baseline when the state store already
        // contains states relevant to this snapshot kind. The regular menu and
        // WPS/Office synthetic sources share one state store but are fetched via
        // separate snapshot calls, so a global "any state exists" check would let
        // one kind (for example a WPS approval refresh running right after a state
        // reset) make the other kind's first snapshot look like mass external
        // additions instead of adopting them as the initial baseline.
        var hasLegacyBaseline = states.Values.Any(state => !state.IsDeleted && includePersistedState(state));
        var hasBaseline = HasPersistedBaseline(states, baselineMarkerId, includePersistedState);
        var isInitializingBaseline = persistDiscoveredStates
                                     && persistSnapshotUpdates
                                     && allowBaselineInitialization
                                     && !hasBaseline;
        // WPS/Office findings use a separate synthetic source and are fetched
        // after the regular menu snapshot. A regular snapshot may already have
        // populated the state store on first run, so it must not make existing
        // WPS associations look like newly detected changes.
        var hasWpsOfficeBaseline = states.ContainsKey(WpsOfficeBaselineMarkerId)
                                   || HasWpsOfficeSyntheticBaseline(states.Values);
        var actualEntries = new Dictionary<string, ContextMenuEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in actualEntriesSource.GroupBy(static item => item.Id, StringComparer.OrdinalIgnoreCase))
        {
            states.TryGetValue(group.Key, out var persistedState);
            actualEntries[group.Key] = await SelectAndNormalizeActualEntryAsync(
                group.ToArray(),
                persistedState?.DesiredEnabled,
                repairDuplicateContainers: persistSnapshotUpdates,
                cancellationToken);
        }

        var results = new List<ContextMenuEntry>();
        var dirty = Windows11ContextMenuCatalog.MigrateStateIdentities(states, actualEntries.Values) && persistSnapshotUpdates;
        var missingStateIdsToRemove = new List<string>();
        // A snapshot carrying an explicit frontend/interactive user context is
        // authoritative for missing-item cleanup. Context-free service snapshots
        // may run before user hives are available and therefore never prune.
        var preserveMissingStates = !allowBaselineInitialization;

        foreach (var entry in actualEntries.Values.OrderBy(static item => item.Category).ThenBy(static item => item.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            states.TryGetValue(entry.Id, out var state);
            if (state is not null && state.IsDeleted)
            {
                // Deleted entries are recovery records only. They are excluded
                // from monitoring identity. If the registry key exists again,
                // discard the obsolete recovery record and classify the key as a
                // normal unknown item under the runtime/offline Added rules.
                if (!string.IsNullOrWhiteSpace(state.BackupFilePath))
                {
                    _backupService.DeleteBackupFile(state.BackupFilePath);
                }

                states.Remove(entry.Id);
                state = null;
                dirty = true;
            }

            if (state is null && IsWpsOfficeSyntheticId(entry.Id))
            {
                state = PersistedContextMenuState.FromEntry(entry);
                // A reset/first-run state store must adopt existing WPS findings
                // as the initial baseline. Otherwise every current WPS ShellNew,
                // association, or icon finding is incorrectly reintroduced into
                // Pending Approvals solely because its acknowledgement was reset.
                state.IsPendingApproval = OfficeSuiteCoexistenceDetector
                    .ShouldMarkNewFindingPendingApproval(hasWpsOfficeBaseline);
                state.UpdatedAtUtc = DateTimeOffset.UtcNow;
                states[entry.Id] = state;
                dirty = true;
            }

            // 1.7.2 used this global CLSID list for classic Shell Extension
            // toggles. It is deliberately not mutated here: the value might have
            // been created by an administrator or another tool. Surface it as a
            // separate compatibility warning instead of claiming this physical
            // registration is effectively enabled.
            var hasLegacyGlobalShellExtensionBlock = HasLegacyGlobalShellExtensionBlock(entry);
            var isPinToStart = string.Equals(entry.Id, RecycleBinPinToStartMutation.Id, StringComparison.OrdinalIgnoreCase);
            var issue = isPinToStart ? null : GetConsistencyIssue(entry, state, hasLegacyGlobalShellExtensionBlock);
            var changeKind = isPinToStart ? ContextMenuChangeKind.None : IsWpsOfficeSyntheticId(entry.Id)
                ? state?.IsPendingApproval == true
                    ? entry.DetectedChangeKind
                    : ContextMenuChangeKind.None
                : GetDetectedChangeKind(entry, state, hasBaseline);
            var changeDetails = IsWpsOfficeSyntheticId(entry.Id)
                ? changeKind == ContextMenuChangeKind.None
                    ? null
                    : entry.DetectedChangeDetails
                : GetDetectedChangeDetails(entry, state, changeKind);
            var merged = entry with
            {
                CanManageSubMenuItems = entry.CanManageSubMenuItems
                    || state?.DisabledSubMenuReferences.Count > 0,
                IsPendingApproval = state?.IsPendingApproval ?? false,
                HasBackup = !string.IsNullOrWhiteSpace(state?.BackupFilePath),
                DeletedAtUtc = state?.DeletedAtUtc,
                IsPresentInRegistry = true,
                HasConsistencyIssue = !string.IsNullOrWhiteSpace(issue),
                ConsistencyIssue = issue,
                HasLegacyGlobalShellExtensionBlock = hasLegacyGlobalShellExtensionBlock,
                DetectedChangeKind = changeKind,
                DetectedChangeDetails = changeDetails
            };

            results.Add(merged);

            if (state is null)
            {
                if (isInitializingBaseline && !isPinToStart)
                {
                    // The first persisted snapshot becomes the baseline that later
                    // runs compare against for change detection and approvals. Once
                    // a baseline exists, unknown entries must remain marked as Added
                    // until the user explicitly acknowledges them.
                    states[entry.Id] = PersistedContextMenuState.FromEntry(merged);
                    dirty = true;
                }

                continue;
            }

            if (persistSnapshotUpdates && state.ConsecutiveMissingSnapshots != 0)
            {
                state.ConsecutiveMissingSnapshots = 0;
                dirty = true;
            }

            if (persistSnapshotUpdates && changeKind == ContextMenuChangeKind.None)
            {
                dirty |= UpdateMetadata(state, merged);
            }
        }

        foreach (var state in states.Values
                     .Where(state => includePersistedState(state) && !actualEntries.ContainsKey(state.Id))
                     .OrderBy(static state => state.Category)
                     .ThenBy(static state => state.DisplayName, StringComparer.OrdinalIgnoreCase))
        {
            if (!state.IsDeleted && preserveMissingStates)
            {
                // Service startup can happen before all per-user classes and packaged
                // COM registrations are fully visible. Keeping the baseline alive
                // until the first fully interactive snapshot has completed prevents the entire
                // catalog from being
                // re-quarantined as "new" once those registrations appear.
                continue;
            }

            // External removals are intentionally silent in the UI, but they still
            // need to be removed from the persisted baseline. Otherwise a later
            // reinstall looks like an old known item instead of a genuinely new one.
            if (ContextMenuChangeClassifier.ShouldRemoveMissingState(state))
            {
                if (!persistSnapshotUpdates)
                {
                    continue;
                }

                state.ConsecutiveMissingSnapshots++;
                dirty = true;
                if (state.ConsecutiveMissingSnapshots < 2)
                {
                    // Require a settled item to be absent in more than one stable
                    // snapshot before removing its baseline. This avoids startup
                    // races where shell registrations arrive one polling cycle later.
                    continue;
                }

                missingStateIdsToRemove.Add(state.Id);
                continue;
            }

            var issue = state.IsDeleted
                ? GetDeletedConsistencyIssue(state)
                : "The menu item is missing from the registry.";
            var changeKind = !state.IsDeleted && hasBaseline
                ? ContextMenuChangeKind.Removed
                : ContextMenuChangeKind.None;
            var changeDetails = changeKind == ContextMenuChangeKind.Removed
                ? "This item existed the last time the context menu catalog was scanned, but it is now missing from the registry."
                : null;

            results.Add(CreateVirtualEntry(state, issue, changeKind, changeDetails));
        }

        foreach (var stateId in missingStateIdsToRemove)
        {
            states.Remove(stateId);
        }

        if (isInitializingBaseline && baselineMarkerId is not null)
        {
            states[baselineMarkerId] = CreateBaselineMarker(baselineMarkerId);
            dirty = true;
        }
        else if (hasLegacyBaseline
                 && baselineMarkerId is not null
                 && !states.ContainsKey(baselineMarkerId)
                 && persistSnapshotUpdates)
        {
            // One-time migration for state databases created before explicit
            // per-source baseline markers existed.
            states[baselineMarkerId] = CreateBaselineMarker(baselineMarkerId);
            dirty = true;
        }

        PruneTransientStates(states);

        if (dirty)
        {
            await _stateStore.SaveAsync(states, cancellationToken);
        }

        return results;
    }

    private static PersistedContextMenuState CreateBaselineMarker(string markerId)
        => new()
        {
            Id = markerId,
            DisplayName = markerId,
            SourceRootPath = BaselineMarkerSourceRootPath,
            IsDeleted = true,
            UpdatedAtUtc = DateTimeOffset.UtcNow
        };

    internal static bool HasPersistedBaseline(
        IReadOnlyDictionary<string, PersistedContextMenuState> states,
        string? baselineMarkerId,
        Func<PersistedContextMenuState, bool> includePersistedState)
        => baselineMarkerId is not null && states.ContainsKey(baselineMarkerId)
           || states.Values.Any(state => !state.IsDeleted && includePersistedState(state));

    /// <summary>
    /// Applies desired State Async.
    /// </summary>
    public async Task<PipeResponse> ApplyDesiredStateAsync(
        string itemId,
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null,
        ContextMenuEntry? fallbackItem = null)
        => await RunPersistentStateOperationAsync(
            () => ApplyDesiredStateCoreAsync(itemId, enable, cancellationToken, userContext, fallbackItem, userInitiated: true),
            cancellationToken);

    private async Task<PipeResponse> ApplyDesiredStateCoreAsync(
        string itemId,
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext,
        ContextMenuEntry? fallbackItem,
        bool markPendingApproval = false,
        ContextMenuChangeKind? pendingApprovalChangeKind = null,
        IReadOnlyList<ContextMenuEntry>? resolvedSnapshot = null,
        IReadOnlyDictionary<string, PersistedContextMenuState>? preSnapshotStates = null,
        bool userInitiated = false,
        bool restoreMachineBlock = false,
        bool applicationScope = false)
    {
        if (string.Equals(itemId, RecycleBinPinToHomeId, StringComparison.OrdinalIgnoreCase))
        {
            return await ApplyRecycleBinPinToHomeStateAsync(enable, cancellationToken, userContext);
        }
        if (string.Equals(itemId, RecycleBinPinToStartMutation.Id, StringComparison.OrdinalIgnoreCase))
            return await ApplyRecycleBinPinToStartStateAsync(enable, cancellationToken, userContext);

        preSnapshotStates ??= enable ? await _stateStore.LoadAsync(cancellationToken) : null;
        var isWindows11Target = fallbackItem?.IsWindows11ContextMenu == true
            || itemId.StartsWith("win11|", StringComparison.OrdinalIgnoreCase)
            || itemId.StartsWith("win11-system|", StringComparison.OrdinalIgnoreCase);
        var isPhysicalBatchTarget = GetFileTypeBatchMarkerIndex(itemId) >= 0
            && fallbackItem?.FileTypeBatchMatchKind is not null and not FileTypeBatchMatchKind.None;
        var snapshot = resolvedSnapshot ?? (isPhysicalBatchTarget
            ? (IReadOnlyList<ContextMenuEntry>)[]
            : isWindows11Target
            ? userInitiated
                ? await GetWindows11MutationSnapshotAsync(cancellationToken, userContext)
                : await GetSnapshotAsync(cancellationToken, userContext)
            : await GetClassicSnapshotAsync(cancellationToken, userContext, persistUpdates: userContext is not null));
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            var validatedFallback = TryUseSceneFallbackItem(itemId, fallbackItem);
            var physicalCandidates = await FindEntriesByIdAsync(itemId, cancellationToken, userContext);
            var resolvedCandidates = physicalCandidates;
            var expectedHandlerClsid = fallbackItem?.EntryKind == ContextMenuEntryKind.ShellExtension
                ? fallbackItem.HandlerClsid
                : null;

            if (!string.IsNullOrWhiteSpace(expectedHandlerClsid))
            {
                resolvedCandidates = physicalCandidates
                    .Where(candidate => candidate.EntryKind != ContextMenuEntryKind.ShellExtension
                                        || string.Equals(candidate.HandlerClsid, expectedHandlerClsid, StringComparison.OrdinalIgnoreCase))
                    .ToArray();

                if (physicalCandidates.Count > 0 && resolvedCandidates.Count == 0)
                {
                    await _logger.LogAsync(
                        RuntimeLogLevel.Warning,
                        $"SceneItemPhysicalResolutionFailed: ItemId={itemId}, RequestedEnabled={enable}, RegularSnapshotMiss=True, FallbackSupplied=True, FallbackValidated={validatedFallback is not null}, FallbackBackendRegistryPath={fallbackItem?.BackendRegistryPath ?? "<none>"}, ExpectedHandlerClsid={expectedHandlerClsid}, PhysicalCandidateCount={physicalCandidates.Count}, PhysicalHandlerClsids={string.Join(";", physicalCandidates.Select(static candidate => candidate.HandlerClsid ?? "<none>"))}, Reason=HandlerClsidMismatch.",
                        cancellationToken);
                    return CreateFailure(
                        $"The physical Shell Extension registration for '{itemId}' no longer matches the requested handler identity.",
                        fallbackItem);
                }
            }

            item = SelectPreferredDeleteCandidate(resolvedCandidates) ?? validatedFallback;
            await _logger.LogAsync(
                $"SceneItemPhysicalResolution: ItemId={itemId}, RequestedEnabled={enable}, RegularSnapshotMiss=True, FallbackSupplied={fallbackItem is not null}, FallbackValidated={validatedFallback is not null}, FallbackBackendRegistryPath={fallbackItem?.BackendRegistryPath ?? "<none>"}, PhysicalCandidateCount={physicalCandidates.Count}, ResolvedCandidateCount={resolvedCandidates.Count}, ResolvedBackendRegistryPath={item?.BackendRegistryPath ?? "<none>"}, ResolvedHandlerClsid={item?.HandlerClsid ?? "<none>"}.",
                cancellationToken);
        }

        if (item is null)
        {
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"SceneItemPhysicalResolutionFailed: ItemId={itemId}, RequestedEnabled={enable}, RegularSnapshotMiss=True, FallbackSupplied={fallbackItem is not null}, FallbackBackendRegistryPath={fallbackItem?.BackendRegistryPath ?? "<none>"}, PhysicalCandidateCount=0, Reason=NoValidatedFallbackOrPhysicalCandidate.",
                cancellationToken);
            return CreateFailure($"Menu item '{itemId}' was not found.");
        }

        if (fallbackItem is { IsWindows11ContextMenu: false }
            && !string.IsNullOrWhiteSpace(fallbackItem.BackendRegistryPath))
        {
            var sourceState = await GetContextMenuItemStateAsync(itemId, fallbackItem, cancellationToken, userContext);
            if (sourceState.ErrorCode == PipeErrorCodes.MenuItemRemoved) return sourceState;
            if (!sourceState.Success || sourceState.Item is null)
                return CreateFailure("The selected physical registry source no longer exists; no mutation was attempted.",
                    fallbackItem, PipeErrorCodes.RegistryMutationVerificationFailed);
            item = sourceState.Item;
            if (isPhysicalBatchTarget && !string.Equals(
                    ReadFileTypeBatchFingerprint(item.BackendRegistryPath),
                    fallbackItem.FileTypeBatchFingerprint, StringComparison.Ordinal))
                return CreateFailure("The selected registration changed after discovery; refresh before changing it.",
                    item, PipeErrorCodes.RegistryMutationVerificationFailed);
        }

        if (item.IsDeleted)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' is deleted. Undo the deletion before changing its state.");
        }

        if (!userInitiated && !enable && item.IsWindows11ContextMenu
            && item.Windows11SourceKind == Windows11ContextMenuSourceKind.PackagedCom
            && item.Windows11ClsidImpact?.AllowsAutomaticDisable != true)
            return CreateFailure("This CLSID has shared registrations or incomplete reference evidence. Disabling it is suspended; inspect its references first.", item);

        if (!item.CanToggle)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' uses a Shell Extension registration type without a verified enable/disable operation.", item);
        }

        var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
            "SetEnabled",
            [item.BackendRegistryPath, item.RegistryPath, item.SourceRootPath],
            cancellationToken,
            userContext);
        if (preflight is not null)
        {
            return preflight with { Item = item };
        }

        IReadOnlyList<ContextMenuEntry> plannedPhysicalCandidates = item.IsWindows11ContextMenu
            ? []
            : await FindEntriesByIdAsync(item.Id, cancellationToken, userContext);
        if (!item.IsWindows11ContextMenu
            && !plannedPhysicalCandidates.Any(candidate => string.Equals(
                candidate.BackendRegistryPath,
                item.BackendRegistryPath,
                StringComparison.OrdinalIgnoreCase)))
        {
            return CreateFailure(
                "The selected physical registry source no longer exists; no mutation was attempted.",
                item,
                PipeErrorCodes.RegistryMutationVerificationFailed);
        }

        var states = await _stateStore.LoadAsync(cancellationToken);
        var mutationState = GetOrCreateState(states, item);
        List<Windows11BlockMutation>? win11BlockTransactions = null;
        var win11Targets = applicationScope && item.IsWindows11ContextMenu
            && item.Windows11SourceKind == Windows11ContextMenuSourceKind.PackagedCom
            && !string.IsNullOrWhiteSpace(item.Windows11PackageFamilyName)
            ? snapshot.Where(entry => entry.IsWindows11ContextMenu
                && entry.Windows11SourceKind == Windows11ContextMenuSourceKind.PackagedCom
                && string.Equals(entry.Windows11PackageFamilyName, item.Windows11PackageFamilyName, StringComparison.OrdinalIgnoreCase)).ToArray()
            : [item];
        IShellVerbVisibilityMutation? shellVerbTransaction = null;
        ShellExtensionMutationTransaction? shellExtensionTransaction = null;
        var mutationId = Guid.NewGuid();
        var mutationApplied = false;
        var physicalVerificationSucceeded = false;
        var logicalVerificationSucceeded = false;
        var stateSaveSucceeded = false;

        if (!enable
            && item.EntryKind == ContextMenuEntryKind.ShellVerb
            && !item.IsWindows11ContextMenu
            && IsProtectedActivationVerb(item, userContext, out var activationReason))
        {
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"ClassicMutationRejected: TransactionId={mutationId}, ItemId={item.Id}, EntryKind={item.EntryKind}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, KeyName={item.KeyName}, RequestedEnabled={enable}, AssociationSourceKind={GetAssociationSourceKind(item)}, ParentShellDefaultVerb={ReadParentShellDefaultVerb(item.BackendRegistryPath) ?? "<none>"}, ErrorCode={PipeErrorCodes.FileTypeActivationVerbProtected}, Reason={activationReason}.",
                cancellationToken);
            return CreateFailure(
                "This active file-type open verb is protected because hiding it could change double-click/default activation behavior.",
                item,
                PipeErrorCodes.FileTypeActivationVerbProtected);
        }

        await _logger.LogAsync(
            $"ClassicMutationStarted: TransactionId={mutationId}, ItemId={item.Id}, EntryKind={item.EntryKind}, KeyName={item.KeyName}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, RequestedEnabled={enable}, SourceRootPath={item.SourceRootPath}, IsSceneOnly={!snapshot.Any(entry => string.Equals(entry.Id, item.Id, StringComparison.OrdinalIgnoreCase))}, PhysicalCandidateCount={plannedPhysicalCandidates.Count}, EffectivePhysicalPath={item.BackendRegistryPath}, ShadowedPhysicalPaths={string.Join(";", plannedPhysicalCandidates.Where(candidate => !string.Equals(candidate.BackendRegistryPath, item.BackendRegistryPath, StringComparison.OrdinalIgnoreCase)).Select(static candidate => candidate.BackendRegistryPath))}, AssociationSourceKind={GetAssociationSourceKind(item)}, ParentShellDefaultVerb={ReadParentShellDefaultVerb(item.BackendRegistryPath) ?? "<none>"}, NormalizedCommandExecutable={item.FilePath ?? "<none>"}, ControlDomain={(item.IsWindows11ContextMenu ? item.Windows11SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore ? "Win11SystemCommandStore" : "Win11PackagedCom" : item.EntryKind == ContextMenuEntryKind.ShellVerb ? "ClassicShellVerb" : "ClassicShellExtension")}.",
            cancellationToken);

        try
        {
            if (item.IsWindows11ContextMenu
                && item.Windows11SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore)
            {
                var systemResponse = await _windows11Catalog.SetSystemCommandEnabledAsync(
                    item.KeyName, enable, operationId: null, cancellationToken);
                if (!systemResponse.Success)
                {
                    return CreateFailure(systemResponse.Message, item, systemResponse.ErrorCode);
                }

                mutationApplied = true;
            }
            else if (item.IsWindows11ContextMenu)
            {
                _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                    $"Win11ClsidMutation: TransactionId={mutationId}, ItemId={item.Id}, Sid={userContext?.Sid}, Clsids=[{item.HandlerClsid}], Enable={enable}, Automatic={markPendingApproval}, Impact={System.Text.Json.JsonSerializer.Serialize(item.Windows11ClsidImpact)}, ExplorerValidated=False.");
                win11BlockTransactions = [];
                foreach (var target in win11Targets.DistinctBy(entry => entry.HandlerClsid, StringComparer.OrdinalIgnoreCase))
                {
                    var transaction = Windows11BlocksService.CreateMutation(
                        target.HandlerClsid ?? target.KeyName, userContext, enable, _logger, restoreMachineBlock);
                    win11BlockTransactions.Add(transaction);
                    var targetState = GetOrCreateState(states, target);
                    targetState.Windows11BlockBackups ??= [];
                    foreach (var backup in transaction.Backups)
                    {
                        var values = System.Text.Json.JsonSerializer.Serialize(backup.OriginalValues);
                        if (!targetState.Windows11BlockBackups.Any(existing =>
                                existing.PhysicalRegistryPath.Equals(backup.PhysicalRegistryPath, StringComparison.OrdinalIgnoreCase)
                                && System.Text.Json.JsonSerializer.Serialize(existing.OriginalValues) == values))
                            targetState.Windows11BlockBackups.Add(backup);
                    }
                }
                // Persist exact recovery evidence before changing any selected menu.
                if (win11BlockTransactions.Any(transaction => transaction.Backups.Count > 0))
                    await _stateStore.SaveAsync(states, cancellationToken);
                _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                    $"Win11ApplicationMutationPlan: TransactionId={mutationId}, ApplicationScope={applicationScope}, Targets={System.Text.Json.JsonSerializer.Serialize(win11Targets.Select(entry => new { entry.Id, entry.HandlerClsid, entry.Windows11ClsidImpact }))}.");
                foreach (var transaction in win11BlockTransactions) transaction.Apply();
                foreach (var transaction in win11BlockTransactions)
                    _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                        $"Win11BlockedReadBack: TransactionId={mutationId}, After={transaction.ReadBack()}.");
                mutationApplied = win11BlockTransactions.Any(transaction => transaction.Applied);
                _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                    $"Win11BlockedPhysicalVerified: TransactionId={mutationId}, Enable={enable}, TargetCount={win11BlockTransactions.Count}, ExplorerValidated=False.");
            }
            else
                switch (item.EntryKind)
                {
                    case ContextMenuEntryKind.ShellVerb:
                        var provenance = FindShellVerbProvenance(mutationState, item.BackendRegistryPath);
                        if (enable && provenance is null && !item.IsEnabled)
                        {
                            PersistedContextMenuState? legacyState = null;
                            preSnapshotStates?.TryGetValue(item.Id, out legacyState);
                            using var key = OpenRegistryKey(item.BackendRegistryPath, writable: false)
                                ?? throw new InvalidOperationException($"Unable to open {item.RegistryPath} for legacy visibility planning.");
                            if (LegacyShellVerbVisibilityRecoveryTransaction.TryCreate(
                                    key, item.BackendRegistryPath, legacyState, item.Id,
                                    out var legacyRecovery, out var recoveryReason))
                            {
                                shellVerbTransaction = legacyRecovery;
                                _logger.LogFireAndForget($"LegacyShellVerbVisibilityRecoveryStarted: TransactionId={mutationId}, ItemId={item.Id}, BackendRegistryPath={item.BackendRegistryPath}, Reason={recoveryReason}.");
                            }
                            else
                            {
                                _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                                    $"LegacyShellVerbVisibilityRecoveryRejected: TransactionId={mutationId}, ItemId={item.Id}, BackendRegistryPath={item.BackendRegistryPath}, Reason={recoveryReason}.");
                            }
                        }
                        shellVerbTransaction ??= CreateShellVerbVisibilityTransaction(item, enable, provenance);
                        ApplyShellVerbVisibilityTransaction(shellVerbTransaction);
                        mutationApplied = shellVerbTransaction.Applied;
                        break;
                    case ContextMenuEntryKind.ShellExtension:
                        shellExtensionTransaction = await CreateShellExtensionMutationTransactionAsync(
                            item,
                            enable,
                            cancellationToken,
                            userContext);
                        shellExtensionTransaction.Apply();
                        mutationApplied = shellExtensionTransaction.AppliedCount > 0;
                        break;
                    default:
                        throw new InvalidOperationException($"Unsupported entry kind: {item.EntryKind}");
                }

            IReadOnlyList<ContextMenuEntry> physicalCandidates = [];
            if (item.EntryKind == ContextMenuEntryKind.ShellVerb && !item.IsWindows11ContextMenu)
            {
                // A File Types or scene item can live outside MonitoredRoots. Re-open
                // the exact stable source before asking the normal catalog to project
                // it, because the normal snapshot intentionally does not enumerate
                // every ProgID root in Software\Classes.
                physicalCandidates = await FindEntriesByIdAsync(itemId, cancellationToken, userContext);
            }

            physicalVerificationSucceeded = true;
            var postWriteSnapshot = item.IsWindows11ContextMenu
                ? _windows11Catalog.RefreshStates(snapshot.Where(static entry => entry.IsWindows11ContextMenu), userContext, cancellationToken)
                : await GetClassicSnapshotAsync(cancellationToken, userContext);
            var refreshedLogical = postWriteSnapshot
                .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
            var refreshed = refreshedLogical;
            ShellVerbMutationReconciliation? shellVerbReconciliation = null;
            ShellExtensionMutationReconciliation? shellExtensionReconciliation = null;
            if (item.EntryKind == ContextMenuEntryKind.ShellVerb && !item.IsWindows11ContextMenu)
            {
                shellVerbReconciliation = ReconcileShellVerbMutation(
                    item,
                    physicalCandidates,
                    refreshedLogical,
                    enable);
                refreshed = shellVerbReconciliation.Entry;
            }
            else if (item.EntryKind == ContextMenuEntryKind.ShellExtension && !item.IsWindows11ContextMenu)
            {
                physicalCandidates = await FindEntriesByIdAsync(itemId, cancellationToken, userContext);
                shellExtensionReconciliation = ReconcileShellExtensionMutation(
                    item,
                    physicalCandidates,
                    refreshedLogical,
                    enable);
                refreshed = shellExtensionReconciliation.Entry;
            }

            if (applicationScope && win11Targets.Any(target => !postWriteSnapshot.Any(actual =>
                    actual.Id.Equals(target.Id, StringComparison.OrdinalIgnoreCase) && actual.IsEnabled == enable)))
                throw new InvalidOperationException("Some menus could not be changed. The changes will be rolled back.");

            if (shellVerbReconciliation is { IsVerified: false }
                || shellExtensionReconciliation is { IsVerified: false }
                || refreshed is null
                || refreshed.IsEnabled != enable)
            {
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"SetEnabledVerificationFailed: ItemId={item.Id}, EntryKind={item.EntryKind}, Category={item.Category}, HandlerClsid={item.HandlerClsid ?? "<none>"}, RequestedEnabled={enable}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, SourceRootPath={item.SourceRootPath}, KeyName={item.KeyName}, PhysicalCandidateCount={shellVerbReconciliation?.MatchingPhysicalCandidateCount ?? shellExtensionReconciliation?.MatchingPhysicalCandidateCount}, PhysicalTargetExists={shellVerbReconciliation?.TargetPathExists ?? shellExtensionReconciliation?.TargetPathExists}, PhysicalMismatchedPaths={shellVerbReconciliation?.MismatchedPhysicalPathsText ?? shellExtensionReconciliation?.MismatchedPhysicalPathsText ?? "<none>"}, ActivePaths={shellExtensionReconciliation?.ActivePathsText ?? "<none>"}, DisabledPaths={shellExtensionReconciliation?.DisabledPathsText ?? "<none>"}, HandlerMismatchedPaths={shellExtensionReconciliation?.HandlerMismatchedPathsText ?? "<none>"}, RefreshedItemId={refreshedLogical?.Id ?? "<none>"}, RefreshedBackendRegistryPath={refreshedLogical?.BackendRegistryPath ?? "<none>"}, RefreshedIsEnabled={refreshedLogical?.IsEnabled}, RefreshedHasConsistencyIssue={refreshedLogical?.HasConsistencyIssue}, LogicalCandidateCount={shellVerbReconciliation?.MatchingLogicalCandidateCount ?? shellExtensionReconciliation?.MatchingLogicalCandidateCount}, DesiredEnabled={shellVerbReconciliation?.DesiredEnabled ?? shellExtensionReconciliation?.DesiredEnabled}, ObservedEnabled={shellVerbReconciliation?.ObservedEnabled ?? shellExtensionReconciliation?.ObservedEnabled}, ReconciliationFailure={shellVerbReconciliation?.FailureReason ?? shellExtensionReconciliation?.FailureReason ?? "<none>"}, ErrorCode={PipeErrorCodes.RegistryMutationVerificationFailed}.",
                    cancellationToken);
                throw new ProtectedRegistryMutationException(
                    PipeErrorCodes.RegistryMutationVerificationFailed,
                    $"The registry change for '{item.DisplayName}' could not be verified after refresh.");
            }

            logicalVerificationSucceeded = true;

            if (shellVerbReconciliation is { UsedPhysicalSourceFallback: true })
            {
                await _logger.LogAsync(
                    $"SetEnabledLogicalReconciliationUsedPhysicalSource: ItemId={item.Id}, EntryKind={item.EntryKind}, Category={item.Category}, RequestedEnabled={enable}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, SourceRootPath={item.SourceRootPath}, KeyName={item.KeyName}, PhysicalCandidateCount={shellVerbReconciliation.MatchingPhysicalCandidateCount}, LogicalCandidateCount={shellVerbReconciliation.MatchingLogicalCandidateCount}, DesiredEnabled={shellVerbReconciliation.DesiredEnabled}, ObservedEnabled={shellVerbReconciliation.ObservedEnabled}.",
                    cancellationToken);
            }

            if (shellExtensionReconciliation is { UsedPhysicalSourceFallback: true })
            {
                await _logger.LogAsync(
                    $"SetEnabledLogicalReconciliationUsedPhysicalSource: ItemId={item.Id}, EntryKind={item.EntryKind}, Category={item.Category}, RequestedEnabled={enable}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, SourceRootPath={item.SourceRootPath}, KeyName={item.KeyName}, HandlerClsid={item.HandlerClsid ?? "<none>"}, PhysicalCandidateCount={shellExtensionReconciliation.MatchingPhysicalCandidateCount}, ActivePaths={shellExtensionReconciliation.ActivePathsText}, DisabledPaths={shellExtensionReconciliation.DisabledPathsText}, LogicalCandidateCount={shellExtensionReconciliation.MatchingLogicalCandidateCount}, DesiredEnabled={shellExtensionReconciliation.DesiredEnabled}, ObservedEnabled={shellExtensionReconciliation.ObservedEnabled}.",
                    cancellationToken);
            }

            // For scene-only classic handlers the global snapshot intentionally has
            // no entry. Persist the verified physical projection so a later scene
            // operation retains the mirror path that actually exists.
            var linkedEntries = applicationScope && item.IsWindows11ContextMenu
                ? win11Targets.SelectMany(target => GetStateLinkedEntries(postWriteSnapshot,
                    postWriteSnapshot.First(entry => entry.Id.Equals(target.Id, StringComparison.OrdinalIgnoreCase))))
                    .DistinctBy(entry => entry.Id, StringComparer.OrdinalIgnoreCase).ToArray()
                : GetStateLinkedEntries(postWriteSnapshot, refreshed);
            foreach (var linkedEntry in linkedEntries)
            {
                // The post-write projection is the new baseline. The pre-write
                // entry can have different mirror paths and visibility metadata.
                RecordVerifiedSwitchState(
                    states,
                    linkedEntry,
                    markPendingApproval && string.Equals(linkedEntry.Id, item.Id, StringComparison.OrdinalIgnoreCase),
                    pendingApprovalChangeKind);
            }

            if (shellVerbTransaction is not null)
            {
                mutationState.ShellVerbVisibilityProvenance ??= [];
                mutationState.ShellVerbVisibilityProvenance.RemoveAll(provenance =>
                    string.Equals(provenance.PhysicalRegistryPath, item.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));
                if (!enable && shellVerbTransaction.Provenance is not null)
                {
                    mutationState.ShellVerbVisibilityProvenance.Add(shellVerbTransaction.Provenance);
                }
            }

            PruneTransientStates(states);
            await _stateStore.SaveAsync(states, cancellationToken);
            stateSaveSucceeded = true;
            VerifiedSwitchCommitted?.Invoke(userContext, linkedEntries);
            NotifyAssociationsChangedBestEffort("SetEnabled", mutationId);

            _logger.LogFireAndForget($"{(enable ? "Enabled" : "Disabled")} {item.DisplayName} ({item.RegistryPath}).");
            if (shellVerbTransaction is LegacyShellVerbVisibilityRecoveryTransaction)
            {
                _logger.LogFireAndForget($"LegacyShellVerbVisibilityRecoverySucceeded: TransactionId={mutationId}, ItemId={item.Id}, BackendRegistryPath={item.BackendRegistryPath}, Reason=Committed.");
            }
            _logger.LogFireAndForget(
                $"ClassicMutationCompleted: TransactionId={mutationId}, MutationApplied={mutationApplied}, PhysicalVerificationSucceeded={physicalVerificationSucceeded}, LogicalVerificationSucceeded={logicalVerificationSucceeded}, StateSaveSucceeded={stateSaveSucceeded}, RollbackAttempted=False, RollbackSucceeded=NotApplicable, RollbackConflict=False, FinalObservedState={refreshed.IsEnabled}.");

            return new PipeResponse
            {
                Success = true,
                Message = $"{(enable ? "Enabled" : "Disabled")} {item.DisplayName}.",
                Items = item.IsWindows11ContextMenu ? linkedEntries.Select(entry => entry with
                {
                    IsPendingApproval = markPendingApproval && string.Equals(entry.Id, item.Id, StringComparison.OrdinalIgnoreCase),
                    DetectedChangeKind = ContextMenuChangeKind.None,
                    DetectedChangeDetails = null
                }).ToArray() : [],
                Item = refreshed with
                {
                    IsPendingApproval = markPendingApproval,
                    DetectedChangeKind = ContextMenuChangeKind.None,
                    DetectedChangeDetails = null
                }
            };
        }
        catch (Exception ex) when (win11BlockTransactions is not null)
        {
            var results = win11BlockTransactions.AsEnumerable().Reverse().Select(transaction => transaction.TryRollback()).ToArray();
            var rollback = new ShellVerbRollbackResult(results.Any(result => result.Attempted),
                results.All(result => result.Succeeded), results.Any(result => result.Conflict),
                string.Join("; ", results.Where(result => result.Error is not null).Select(result => result.Error)));
            var code = !rollback.Attempted
                ? PipeErrorCodes.RegistryMutationVerificationFailed
                : rollback.Succeeded && !rollback.Conflict
                    ? PipeErrorCodes.RegistryMutationRolledBack : PipeErrorCodes.RegistryMutationRollbackConflict;
            _logger.LogFireAndForget(RuntimeLogLevel.Warning,
                $"Win11BlockedMutationFailed: TransactionId={mutationId}, ItemId={item.Id}, PhysicalVerificationSucceeded={physicalVerificationSucceeded}, StateSaveSucceeded={stateSaveSucceeded}, RollbackAttempted={rollback.Attempted}, RollbackSucceeded={rollback.Succeeded}, RollbackConflict={rollback.Conflict}, Exception={ex}, RollbackError={rollback.Error}.");
            var outcome = !rollback.Attempted ? " No registry write was committed."
                : rollback.Succeeded ? " Registry rollback was verified."
                : " Registry outcome is uncertain; refresh and inspect before retrying.";
            return CreateFailure(ex.Message + outcome, item, code);
        }
        catch (Exception ex) when (shellVerbTransaction is not null)
        {
            mutationApplied = shellVerbTransaction.Applied;
            var rollback = TryRollbackShellVerbVisibilityTransaction(shellVerbTransaction);
            if (shellVerbTransaction is LegacyShellVerbVisibilityRecoveryTransaction)
            {
                var recoveryEvent = !mutationApplied
                    ? "LegacyShellVerbVisibilityRecoveryRejected"
                    : rollback.Conflict || !rollback.Succeeded
                        ? "LegacyShellVerbVisibilityRecoveryConflict"
                        : "LegacyShellVerbVisibilityRecoveryRolledBack";
                _logger.LogFireAndForget(recoveryEvent == "LegacyShellVerbVisibilityRecoveryRolledBack" ? RuntimeLogLevel.Information : RuntimeLogLevel.Warning,
                    $"{recoveryEvent}: TransactionId={mutationId}, ItemId={item.Id}, BackendRegistryPath={item.BackendRegistryPath}, Reason={ex.GetType().Name}, RollbackError={rollback.Error ?? "<none>"}.");
            }
            var errorCode = ex is ProtectedRegistryMutationException { ErrorCode: PipeErrorCodes.RegistrySecurityRestoreFailed }
                ? PipeErrorCodes.RegistrySecurityRestoreFailed
                : rollback.Conflict || !rollback.Succeeded
                ? PipeErrorCodes.RegistryMutationRollbackConflict
                : mutationApplied
                    ? PipeErrorCodes.RegistryMutationRolledBack
                    : ex is ShellVerbMutationException shellVerbException
                        ? shellVerbException.ErrorCode
                        : ex is ProtectedRegistryMutationException protectedException
                            ? protectedException.ErrorCode
                            : PipeErrorCodes.RegistryMutationVerificationFailed;
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"ClassicMutationCompleted: TransactionId={mutationId}, MutationApplied={mutationApplied}, PhysicalVerificationSucceeded={physicalVerificationSucceeded}, LogicalVerificationSucceeded={logicalVerificationSucceeded}, StateSaveSucceeded={stateSaveSucceeded}, RollbackAttempted={rollback.Attempted}, RollbackSucceeded={rollback.Succeeded}, RollbackConflict={rollback.Conflict}, FinalObservedState=Unknown, ErrorCode={errorCode}, RollbackError={rollback.Error ?? "<none>"}, Exception={ex}",
                CancellationToken.None);
            var message = rollback.Conflict || !rollback.Succeeded
                ? $"{ex.Message} The registry rollback could not be completed safely because the registration changed concurrently."
                : mutationApplied
                    ? $"{ex.Message} The registry change was rolled back and verified."
                    : ex.Message;
            return CreateFailure(message, item, errorCode);
        }
        catch (Exception ex) when (shellExtensionTransaction is not null)
        {
            mutationApplied = shellExtensionTransaction.AppliedCount > 0;
            var rollback = shellExtensionTransaction.TryRollback();
            var errorCode = rollback.Conflict || !rollback.Succeeded
                ? PipeErrorCodes.RegistryMutationRollbackConflict
                : mutationApplied
                    ? PipeErrorCodes.RegistryMutationRolledBack
                    : PipeErrorCodes.RegistryMutationVerificationFailed;
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"ClassicMutationCompleted: TransactionId={mutationId}, MutationApplied={mutationApplied}, PhysicalVerificationSucceeded={physicalVerificationSucceeded}, LogicalVerificationSucceeded={logicalVerificationSucceeded}, StateSaveSucceeded={stateSaveSucceeded}, RollbackAttempted={rollback.Attempted}, RollbackSucceeded={rollback.Succeeded}, RollbackConflict={rollback.Conflict}, FinalObservedState=Unknown, ErrorCode={errorCode}, RollbackError={rollback.Error ?? "<none>"}, Exception={ex}",
                CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The Shell Extension rollback could not be completed safely."
                    : mutationApplied
                        ? $"{ex.Message} The Shell Extension changes were rolled back and verified."
                        : ex.Message,
                item,
                errorCode);
        }
        catch (ShellVerbMutationException ex)
        {
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"ClassicMutationCompleted: TransactionId={mutationId}, MutationApplied=False, PhysicalVerificationSucceeded=False, LogicalVerificationSucceeded=False, StateSaveSucceeded=False, RollbackAttempted=False, RollbackSucceeded=NotApplicable, RollbackConflict=False, ErrorCode={ex.ErrorCode}, Exception={ex}",
                CancellationToken.None);
            return CreateFailure(ex.Message, item, ex.ErrorCode);
        }
        catch (ProtectedRegistryMutationException ex)
        {
            await _logger.LogAsync(RuntimeLogLevel.Warning, $"Protected registry mutation failed. ItemId={item.Id}, EntryKind={item.EntryKind}, HandlerClsid={item.HandlerClsid ?? "<none>"}, RequestedEnabled={enable}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, ErrorCode={ex.ErrorCode}, Exception={ex}", CancellationToken.None);
            return CreateFailure(ex.Message, item, ex.ErrorCode);
        }
        catch (UnauthorizedAccessException ex)
        {
            await _logger.LogAsync(RuntimeLogLevel.Warning, $"Registry access denied. ItemId={item.Id}, EntryKind={item.EntryKind}, HandlerClsid={item.HandlerClsid ?? "<none>"}, RequestedEnabled={enable}, RegistryPath={item.RegistryPath}, BackendRegistryPath={item.BackendRegistryPath}, Exception={ex}", CancellationToken.None);
            return CreateFailure("Windows denied access to the registry entry. No changes were applied.", item, PipeErrorCodes.ProtectedRegistryMutationFailed);
        }
        catch (Exception ex)
        {
            await _logger.LogAsync($"Failed to update {item.DisplayName}: {ex.Message}", CancellationToken.None);
            return CreateFailure(ex.Message, item);
        }
        finally
        {
            (shellVerbTransaction as IDisposable)?.Dispose();
        }
    }

    /// <summary>
    /// Applies decision Async.
    /// </summary>
    public async Task<PipeResponse> ApplyDecisionAsync(
        string itemId,
        ContextMenuDecision decision,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => ApplyDecisionCoreAsync(itemId, decision, cancellationToken, userContext),
            cancellationToken);

    private async Task<PipeResponse> ApplyDecisionCoreAsync(
        string itemId,
        ContextMenuDecision decision,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        if (IsWpsOfficeSyntheticId(itemId))
        {
            var wpsSnapshot = await GetWpsOfficePendingApprovalsAsync(cancellationToken, userContext);
            var wpsItem = wpsSnapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
            return await AcknowledgeWpsOfficeSyntheticStateAsync(itemId, wpsItem, cancellationToken);
        }

        var preSnapshotStates = decision == ContextMenuDecision.Allow
            ? await _stateStore.LoadAsync(cancellationToken)
            : null;
        var snapshot = await GetSnapshotAsync(cancellationToken, userContext);
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));

        return decision switch
        {
            ContextMenuDecision.Allow => item is null
                ? CreateFailure($"Menu item '{itemId}' was not found.")
                : await ApplyDesiredStateCoreAsync(itemId, enable: true, cancellationToken, userContext, null, resolvedSnapshot: snapshot, preSnapshotStates: preSnapshotStates, userInitiated: true),
            ContextMenuDecision.Deny => item is null
                ? await RemovePendingApprovalStateAsync(itemId, cancellationToken)
                : await ApplyDesiredStateCoreAsync(itemId, enable: false, cancellationToken, userContext, null, resolvedSnapshot: snapshot, userInitiated: true),
            ContextMenuDecision.Remove => await RemovePendingApprovalItemAsync(item, itemId, cancellationToken, userContext),
            _ => CreateFailure("Unknown approval decision.")
        };
    }
    /// <summary>
    /// Executes acknowledge Item State Async.
    /// </summary>
    public async Task<PipeResponse> AcknowledgeItemStateAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null,
        ContextMenuEntry? original = null)
        => await RunPersistentStateOperationAsync(
            () => AcknowledgeItemStateCoreAsync(itemId, cancellationToken, userContext, original),
            cancellationToken);

    private async Task<PipeResponse> AcknowledgeItemStateCoreAsync(
        string itemId, CancellationToken cancellationToken, BackendUserContext? userContext,
        ContextMenuEntry? original)
    {
        if (userContext is null)
            return CreateFailure("Cannot acknowledge a menu change without the frontend user context.");
        using var frontendHive = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
        if (frontendHive is null) return CreateFailure("The frontend user's registry hive is not loaded.");
        if (original is not null && !string.Equals(original.Id, itemId, StringComparison.OrdinalIgnoreCase))
            return CreateFailure("The requested item identity does not match its source.");

        var states = await _stateStore.LoadAsync(cancellationToken);
        states.TryGetValue(itemId, out var previousState);
        // Published ID-only clients still use persisted physical provenance when available.
        if (original is null && previousState is not null) original = previousState.ToDeletedEntry() with
        {
            IsDeleted = previousState.IsDeleted,
            IsPresentInRegistry = !previousState.IsDeleted
        };
        if (previousState is { IsDeleted: true })
        {
            if (!string.Equals(original?.BackendRegistryPath, previousState.BackendRegistryPath, StringComparison.OrdinalIgnoreCase)
                || !IsAuthenticatedClassesPath(previousState.BackendRegistryPath, userContext))
                return CreateFailure("The recovery record does not belong to the authenticated source.");
            previousState.IsPendingApproval = false;
            previousState.SuppressNextDetection = false;
            previousState.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            return _stateStore.IsCurrentHostIdentityVerified
                ? new PipeResponse { Success = true, Item = previousState.ToDeletedEntry(), Message = "Deleted state acknowledged." }
                : CreateFailure("The state database could not be committed for the current host.");
        }
        ContextMenuEntry? actualEntry;
        if (original is { IsWindows11ContextMenu: false }
            && !itemId.StartsWith("special:", StringComparison.OrdinalIgnoreCase))
        {
            var read = await GetContextMenuItemStateAsync(itemId, original, cancellationToken, userContext);
            if (!read.Success) return read;
            actualEntry = read.Item;
        }
        else if (original is null && !itemId.StartsWith("special:", StringComparison.OrdinalIgnoreCase))
        {
            actualEntry = await TryFindEntryByIdAsync(itemId, cancellationToken, userContext);
        }
        else
        {
            // Synthetic and Win11 findings retain their own discovery semantics.
            actualEntry = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        }

        if (actualEntry is not null)
        {
            var backupPath = previousState?.BackupFilePath;
            var state = GetOrCreateState(states, actualEntry);
            state.IsDeleted = false;
            state.IsPendingApproval = false;
            state.SuppressNextDetection = false;
            state.BackupFilePath = null;
            state.DeletedAtUtc = null;
            state.DesiredEnabled = actualEntry.IsEnabled;
            state.ObservedEnabled = actualEntry.IsEnabled;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            PruneTransientStates(states);
            await _stateStore.SaveAsync(states, cancellationToken);
            if (!_stateStore.IsCurrentHostIdentityVerified)
                return CreateFailure("The state database could not be committed for the current host.");
            if (!string.IsNullOrWhiteSpace(backupPath))
            {
                try { _backupService.DeleteBackupFile(backupPath); }
                catch (Exception ex) { _logger.LogFireAndForget(RuntimeLogLevel.Warning, $"AcknowledgedBackupCleanupFailed: ItemId={itemId}, Exception={ex}"); }
            }
            return new PipeResponse
            {
                Success = true,
                Message = $"Synchronized {actualEntry.DisplayName} with the current registry state.",
                Item = actualEntry with { IsDeleted = false, IsPendingApproval = false, HasBackup = false,
                    DeletedAtUtc = null, DetectedChangeKind = ContextMenuChangeKind.None, DetectedChangeDetails = null }
            };
        }

        if (previousState is not null)
        {
            states.Remove(itemId);
            await _stateStore.SaveAsync(states, cancellationToken);
            if (!_stateStore.IsCurrentHostIdentityVerified)
                return CreateFailure("The state database could not be committed for the current host.");
        }
        return new PipeResponse { Success = true, Message = "Item state acknowledged." };
    }

    /// <summary>
    /// Applies shell Attribute Async.
    /// </summary>
    public async Task<PipeResponse> ApplyShellAttributeAsync(
        string itemId,
        ContextMenuShellAttribute attribute,
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => ApplyShellAttributeCoreAsync(itemId, attribute, enable, cancellationToken, userContext),
            cancellationToken);

    private async Task<PipeResponse> ApplyShellAttributeCoreAsync(
        string itemId,
        ContextMenuShellAttribute attribute,
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var snapshot = await GetSnapshotAsync(cancellationToken, userContext);
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return CreateFailure($"Menu item '{itemId}' was not found.");
        }

        if (item.EntryKind != ContextMenuEntryKind.ShellVerb)
        {
            return CreateFailure("Only shell verb items support extra shell attributes.", item);
        }

        if (item.IsDeleted)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' is deleted. Undo the deletion before editing its attributes.", item);
        }

        if (IsProtectedActivationVerb(item, userContext, out _))
        {
            return CreateFailure(
                "Generic attribute changes are blocked for an active file-type open verb.",
                item,
                PipeErrorCodes.FileTypeActivationVerbProtected);
        }

        var valueName = GetShellVerbAttributeValueName(attribute);
        RegistryValueMutationTransaction? transaction = null;

        try
        {
            using (var key = OpenRegistryKey(item.BackendRegistryPath, writable: false)
                   ?? throw new InvalidOperationException($"Unable to open {item.RegistryPath}."))
            {
                transaction = RegistryValueMutationTransaction.Create(
                    key,
                    item.BackendRegistryPath,
                    new PersistedRegistryValueSnapshot
                    {
                        Name = valueName,
                        Existed = enable,
                        Kind = (int)RegistryValueKind.String,
                        StringValue = string.Empty
                    });
            }
            ApplyRegistryValueTransaction(transaction);

            var refreshed = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase))
                ?? item;

            var states = await _stateStore.LoadAsync(cancellationToken);
            var state = GetOrCreateState(states, item);
            state.OnlyWithShift = attribute == ContextMenuShellAttribute.OnlyWithShift ? enable : state.OnlyWithShift;
            state.OnlyInExplorer = attribute == ContextMenuShellAttribute.OnlyInExplorer ? enable : state.OnlyInExplorer;
            state.NoWorkingDirectory = attribute == ContextMenuShellAttribute.NoWorkingDirectory ? enable : state.NoWorkingDirectory;
            state.NeverDefault = attribute == ContextMenuShellAttribute.NeverDefault ? enable : state.NeverDefault;
            state.ShowAsDisabledIfHidden = attribute == ContextMenuShellAttribute.ShowAsDisabledIfHidden ? enable : state.ShowAsDisabledIfHidden;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            NotifyAssociationsChangedBestEffort("SetShellAttribute");
            _logger.LogFireAndForget($"Set attribute {attribute}={(enable ? "on" : "off")} for {item.DisplayName} ({item.RegistryPath}).");

            return new PipeResponse
            {
                Success = true,
                Message = $"Updated {attribute} for {item.DisplayName}.",
                Item = refreshed
            };
        }
        catch (Exception ex)
        {
            var rollback = transaction is null
                ? new ShellVerbRollbackResult(false, true, false, null)
                : TryRollbackRegistryValueTransaction(transaction);
            await _logger.LogAsync($"Failed to set {attribute} for {item.DisplayName}: {ex.Message}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}.", CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The registry rollback could not be completed safely."
                    : transaction?.Applied == true
                        ? $"{ex.Message} The registry change was rolled back and verified."
                        : ex.Message,
                item,
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : transaction?.Applied == true
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : null);
        }
    }

    /// <summary>
    /// Applies display Text Async.
    /// </summary>
    public async Task<PipeResponse> ApplyDisplayTextAsync(
        string itemId,
        string textValue,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => ApplyDisplayTextCoreAsync(itemId, textValue, cancellationToken, userContext),
            cancellationToken);

    private async Task<PipeResponse> ApplyDisplayTextCoreAsync(
        string itemId,
        string textValue,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var snapshot = await GetSnapshotAsync(cancellationToken, userContext);
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return CreateFailure($"Menu item '{itemId}' was not found.");
        }

        if (item.EntryKind != ContextMenuEntryKind.ShellVerb)
        {
            return CreateFailure("Only shell verb items support text changes.", item);
        }

        if (item.IsDeleted)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' is deleted. Undo the deletion before changing its text.", item);
        }

        if (!CanEditDisplayText(item, userContext))
        {
            return CreateFailure("This menu item does not support text changes.", item);
        }

        if (string.IsNullOrWhiteSpace(textValue))
        {
            return CreateFailure("Menu text cannot be empty.", item);
        }

        var parsedText = ShellMetadataResolver.ResolveResourceString(textValue);
        if (string.IsNullOrWhiteSpace(parsedText))
        {
            return CreateFailure("The provided menu text could not be resolved.", item);
        }

        if (parsedText.Length >= 80)
        {
            return CreateFailure("The resolved menu text is too long.", item);
        }

        RegistryValueMutationTransaction? transaction = null;
        try
        {
            using (var menuKey = OpenRegistryKey(item.BackendRegistryPath, writable: false)
                   ?? throw new InvalidOperationException($"Unable to open {item.RegistryPath}."))
            {
                transaction = RegistryValueMutationTransaction.Create(
                    menuKey,
                    item.BackendRegistryPath,
                    new PersistedRegistryValueSnapshot
                    {
                        Name = "MUIVerb",
                        Existed = true,
                        Kind = (int)RegistryValueKind.String,
                        StringValue = textValue
                    });
            }
            ApplyRegistryValueTransaction(transaction);

            var refreshed = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase))
                ?? item;

            var states = await _stateStore.LoadAsync(cancellationToken);
            var state = GetOrCreateState(states, item);
            state.DisplayName = NormalizeDisplayName(parsedText);
            state.EditableText = parsedText;
            state.ObservedEnabled = item.IsEnabled;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            NotifyAssociationsChangedBestEffort("SetDisplayText");

            return new PipeResponse
            {
                Success = true,
                Message = $"Updated display text for {item.DisplayName}.",
                Item = refreshed
            };
        }
        catch (Exception ex)
        {
            var rollback = transaction is null
                ? new ShellVerbRollbackResult(false, true, false, null)
                : TryRollbackRegistryValueTransaction(transaction);
            await _logger.LogAsync($"Failed to update display text for {item.DisplayName}: {ex.Message}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}.", CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The registry rollback could not be completed safely."
                    : transaction?.Applied == true
                        ? $"{ex.Message} The registry change was rolled back and verified."
                        : ex.Message,
                item,
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : transaction?.Applied == true
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : null);
        }
    }

    public async Task<PipeResponse> ApplyCommandTextAsync(
        string itemId,
        string commandText,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => ApplyCommandTextCoreAsync(itemId, commandText, cancellationToken, userContext),
            cancellationToken);

    private async Task<PipeResponse> ApplyCommandTextCoreAsync(
        string itemId,
        string commandText,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var snapshot = await GetSnapshotAsync(cancellationToken, userContext);
        var item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        if (item is null)
        {
            return CreateFailure($"Menu item '{itemId}' was not found.");
        }

        if (item.EntryKind != ContextMenuEntryKind.ShellVerb)
        {
            return CreateFailure("Only shell verb items support command text changes.", item);
        }

        if (item.IsWindows11ContextMenu)
        {
            return CreateFailure("Windows 11 context menu items do not support command text changes here.", item);
        }

        if (!item.IsPresentInRegistry || item.IsDeleted)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' must exist in the registry before changing its command.", item);
        }

        if (!item.CanEditCommandText)
        {
            return CreateFailure("This menu item does not support command text changes.", item);
        }

        if (string.IsNullOrWhiteSpace(commandText))
        {
            return CreateFailure("Command cannot be empty.", item);
        }

        if (IsProtectedActivationVerb(item, userContext, out _))
        {
            return CreateFailure(
                "Generic command editing is blocked for an active file-type open verb.",
                item,
                PipeErrorCodes.FileTypeActivationVerbProtected);
        }

        using (var itemKey = OpenRegistryKey(item.BackendRegistryPath, writable: false))
        {
            if (itemKey is null)
            {
                return CreateFailure($"Unable to open {item.RegistryPath}.", item);
            }

            using var commandKey = itemKey.OpenSubKey("command", writable: false);
            if (!CanEditCommandText(itemKey, commandKey))
            {
                return CreateFailure("This menu item does not support command text changes.", item);
            }
        }

        var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
            "ApplyCommandText",
            [item.BackendRegistryPath, item.RegistryPath, item.SourceRootPath],
            cancellationToken,
            userContext);
        if (preflight is not null)
        {
            return preflight with { Item = item };
        }

        RegistryValueMutationTransaction? transaction = null;
        try
        {
            var commandPath = $@"{item.BackendRegistryPath}\command";
            using (var commandKey = OpenRegistryKey(commandPath, writable: false)
                   ?? throw new InvalidOperationException($"Unable to open {item.RegistryPath}\\command."))
            {
                transaction = RegistryValueMutationTransaction.Create(
                    commandKey,
                    commandPath,
                    new PersistedRegistryValueSnapshot
                    {
                        Name = string.Empty,
                        Existed = true,
                        Kind = (int)RegistryValueKind.String,
                        StringValue = commandText
                    });
            }
            ApplyRegistryValueTransaction(transaction);
            await _logger.LogAsync(
                $"ApplyCommandText: RegistryPath={commandPath}, Result=PhysicalWriteVerified, CommandArgumentsRedacted=True.",
                cancellationToken);

            var refreshed = (await GetReadOnlySnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase))
                ?? item with
                {
                    CommandText = commandText,
                    CanEditCommandText = true,
                    Notes = BuildNotes(item.EntryKind, commandText, item.HandlerClsid)
                };

            var states = await _stateStore.LoadAsync(cancellationToken);
            var state = GetOrCreateState(states, refreshed);
            UpdateMetadata(state, refreshed);
            state.ObservedEnabled = refreshed.IsEnabled;
            RefreshShellVerbProvenanceGeneration(state, item.BackendRegistryPath);
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            NotifyAssociationsChangedBestEffort("SetCommandText");

            return new PipeResponse
            {
                Success = true,
                Message = $"Updated command text for {item.DisplayName}.",
                Item = refreshed with
                {
                    DetectedChangeKind = ContextMenuChangeKind.None,
                    DetectedChangeDetails = null,
                    HasConsistencyIssue = false,
                    ConsistencyIssue = null
                }
            };
        }
        catch (Exception ex)
        {
            var rollback = transaction is null
                ? new ShellVerbRollbackResult(false, true, false, null)
                : TryRollbackRegistryValueTransaction(transaction);
            await _logger.LogAsync(RuntimeLogLevel.Error, $"Failed to update command text for {item.DisplayName}: {ex}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}.", CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The registry rollback could not be completed safely."
                    : transaction?.Applied == true
                        ? $"{ex.Message} The registry change was rolled back and verified."
                        : ex.Message,
                item,
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : transaction?.Applied == true
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : null);
        }
    }

    /// <summary>
    /// Sets enhance Menu Item Enabled Async.
    /// </summary>
    public async Task<PipeResponse> SetEnhanceMenuItemEnabledAsync(
        string groupRegistryPath,
        string definitionXml,
        bool enable,
        string? cultureName,
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(
            () => SetEnhanceMenuItemEnabledCoreAsync(
                groupRegistryPath,
                definitionXml,
                enable,
                cultureName,
                userContext,
                cancellationToken),
            cancellationToken);

    public async Task<PipeResponse> MigrateLegacyEnhanceMenuCommandsAsync(
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(
            () => MigrateLegacyEnhanceMenuCommandsCoreAsync(userContext, cancellationToken),
            cancellationToken);

    private async Task<PipeResponse> MigrateLegacyEnhanceMenuCommandsCoreAsync(
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
    {
        if (userContext is null)
        {
            return CreateFailure("Enhance Menu command migration requires an authenticated interactive user.");
        }

        var migrations = GetLegacyEnhanceMenuCommandMigrations();
        var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
            "MigrateLegacyEnhanceMenuCommands",
            migrations.Select(static migration => migration.RegistryPath),
            cancellationToken,
            userContext);
        if (preflight is not null)
        {
            return preflight;
        }

        var migratedCount = 0;
        using (var userRoot = GetUserRegistryRoot(userContext, writable: false))
        using (var userClasses = userRoot.OpenSubKey(UserClassesPath, writable: false))
        {
            if (userClasses is null)
            {
                return new PipeResponse { Success = true, Message = "No registered Enhance Menu commands required migration." };
            }

            foreach (var migration in migrations)
            {
                cancellationToken.ThrowIfCancellationRequested();
                using var writableRoot = GetUserRegistryRoot(userContext, writable: true);
                using var writableClasses = writableRoot.OpenSubKey(UserClassesPath, writable: true);
                if (writableClasses is not null && TryMigrateRegisteredCommand(writableClasses, migration))
                {
                    migratedCount++;
                    await _logger.LogAsync($"Migrated Enhance Menu command. SID={userContext.Sid}, RegistryPath={migration.RegistryPath}.", CancellationToken.None);
                }
            }
        }

        if (migratedCount > 0)
        {
            ShellChangeNotifier.NotifyAssociationsChanged();
        }

        return new PipeResponse
        {
            Success = true,
            Message = $"Migrated {migratedCount} previously registered Enhance Menu command(s)."
        };

    }

    private async Task<PipeResponse> SetEnhanceMenuItemEnabledCoreAsync(
        string groupRegistryPath,
        string definitionXml,
        bool enable,
        string? cultureName,
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(groupRegistryPath))
        {
            return CreateFailure("The enhance-menu group registry path is required.");
        }

        if (string.IsNullOrWhiteSpace(definitionXml))
        {
            return CreateFailure("The enhance-menu item definition is required.");
        }

        if (userContext is null)
        {
            return CreateFailure("This operation requires an interactive user context.");
        }

        try
        {
            var itemElement = XElement.Parse(definitionXml);
            var relativeGroupPath = NormalizeClassesRootRelativePath(groupRegistryPath)
                ?? throw new InvalidOperationException("The enhance-menu group path must point into HKCR.");
            var requestedCultureName = cultureName?.Trim();
            var effectiveCultureName = NormalizeEnhanceCultureName(cultureName);
            EnhanceAttributeWriteResult? enhanceWriteResult = null;

            var enhanceTargetRoot = itemElement.Attribute("KeyName") is not null
                ? $@"{relativeGroupPath}\shell"
                : $@"{relativeGroupPath}\shellex\ContextMenuHandlers";
            var protectionPreflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
                "SetEnhanceMenuItemEnabled",
                [enhanceTargetRoot],
                cancellationToken,
                userContext);
            if (protectionPreflight is not null)
            {
                return protectionPreflight;
            }

            if (itemElement.Attribute("KeyName") is not null)
            {
                enhanceWriteResult = SetEnhanceShellItemEnabled(relativeGroupPath, itemElement, enable, effectiveCultureName, userContext, _logger);
            }
            else if (itemElement.Element("Guid") is not null)
            {
                SetEnhanceShellExItemEnabled(relativeGroupPath, itemElement, enable, userContext);
            }
            else
            {
                throw new InvalidOperationException("The enhance-menu item definition could not be recognized.");
            }

            try
            {
                await SyncEnhanceMenuStateAsync(relativeGroupPath, itemElement, enable, userContext, cancellationToken);
            }
            catch (Exception ex)
            {
                await _logger.LogAsync(
                    $"Enhance menu registry update succeeded but state sync failed under {groupRegistryPath}. "
                    + $"KeyName={itemElement.Attribute("KeyName")?.Value?.Trim()}, Guid={itemElement.Element("Guid")?.Value?.Trim()}, Enable={enable}: {ex.Message}",
                    cancellationToken);
            }

            ShellChangeNotifier.NotifyAssociationsChanged();

            if (enable && itemElement.Attribute("KeyName") is not null)
            {
                await _logger.LogAsync(
                    "EnhanceShellItemWrite: "
                    + $"RequestedCulture={requestedCultureName ?? string.Empty}, "
                    + $"NormalizedCulture={effectiveCultureName}, "
                    + $"KeyName={itemElement.Attribute("KeyName")?.Value?.Trim()}, "
                    + $"SelectedMUIVerb={enhanceWriteResult?.MuiVerb ?? string.Empty}, "
                    + $"CultureOverrideApplied={enhanceWriteResult?.CultureOverrideApplied ?? false}.",
                    cancellationToken);
            }

            await _logger.LogAsync(
                $"{(enable ? "Enabled" : "Disabled")} enhance menu item under {groupRegistryPath}. "
                + $"KeyName={itemElement.Attribute("KeyName")?.Value?.Trim()}, Guid={itemElement.Element("Guid")?.Value?.Trim()}, Culture={effectiveCultureName}.",
                cancellationToken);

            return new PipeResponse
            {
                Success = true,
                Message = enable
                    ? "Enhance menu item enabled."
                    : "Enhance menu item disabled."
            };
        }
        catch (Exception ex)
        {
            await _logger.LogAsync($"Failed to update enhance menu item: {ex.Message}", cancellationToken);
            return CreateFailure(ex.Message);
        }
    }

    /// <summary>
    /// Sets detailed edit rule value Async.
    /// </summary>
    public async Task<PipeResponse> SetDetailedEditRuleValueAsync(
        string? storageKind,
        string? path,
        string? section,
        string? keyName,
        string? valueKind,
        string? value,
        string? userSid,
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(storageKind))
        {
            return CreateFailure("The detailed edit rule storage kind is required.");
        }

        if (string.IsNullOrWhiteSpace(path))
        {
            return CreateFailure("The detailed edit rule path is required.");
        }

        if (string.IsNullOrWhiteSpace(keyName))
        {
            return CreateFailure("The detailed edit rule key name is required.");
        }

        try
        {
            if (string.Equals(storageKind, "Registry", StringComparison.OrdinalIgnoreCase))
            {
                if (!string.IsNullOrWhiteSpace(userSid)
                    && (userContext is null
                        || !string.Equals(userSid, userContext.Sid, StringComparison.OrdinalIgnoreCase)))
                {
                    return CreateFailure("The detailed edit user SID does not match the authenticated frontend user.");
                }

                var effectiveUserSid = userSid;
                var normalizedPath = path.Trim().Replace('/', '\\');
                var rootSeparator = normalizedPath.IndexOf('\\');
                var root = rootSeparator < 0 ? normalizedPath : normalizedPath[..rootSeparator];
                var subPath = rootSeparator < 0 ? string.Empty : normalizedPath[(rootSeparator + 1)..];
                if (root.Equals("HKCU", StringComparison.OrdinalIgnoreCase)
                    || root.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
                {
                    if (userContext is null)
                    {
                        return CreateFailure("Detailed edit requires the authenticated frontend user for HKCU writes.");
                    }

                    effectiveUserSid = userContext.Sid;
                }
                else if (root.Equals("HKU", StringComparison.OrdinalIgnoreCase)
                         || root.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
                {
                    var requestedHiveSid = subPath.Split('\\', 2)[0];
                    if (userContext is null
                        || !string.Equals(requestedHiveSid, userContext.Sid, StringComparison.OrdinalIgnoreCase))
                    {
                        return CreateFailure("Detailed edit cannot write a registry hive other than the authenticated frontend user.");
                    }
                }

                var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
                    "SetDetailedEditRuleValue",
                    GetDetailedEditProtectionPathCandidates(path, userContext),
                    cancellationToken,
                    userContext);
                if (preflight is not null)
                {
                    return preflight;
                }

                WriteDetailedEditRegistryValue(path, keyName, valueKind, value, effectiveUserSid);
            }
            else
            {
                throw new InvalidOperationException($"Unsupported backend detailed edit storage kind: {storageKind}");
            }

            await _logger.LogAsync(
                $"Updated detailed edit rule value. Path={path}, KeyName={keyName}, ValueKind={valueKind}, Value={(value is null ? "<delete>" : value)}.",
                cancellationToken);

            return new PipeResponse
            {
                Success = true,
                Message = "Detailed edit rule value updated."
            };
        }
        catch (Exception ex)
        {
            await _logger.LogAsync($"Failed to update detailed edit rule value {path}\\{keyName}: {ex.Message}", cancellationToken);
            return CreateFailure(ex.Message);
        }
    }

    private static IReadOnlyList<string?> GetDetailedEditProtectionPathCandidates(
        string path,
        BackendUserContext? userContext)
    {
        var normalized = path.Trim().Replace('/', '\\');
        var separator = normalized.IndexOf('\\');
        var root = separator < 0 ? normalized : normalized[..separator];
        var subPath = separator < 0 ? string.Empty : normalized[(separator + 1)..].Trim('\\');
        const string machineClassesPrefix = @"SOFTWARE\Classes";
        const string userClassesPrefix = @"Software\Classes";

        if (root.Equals("HKCR", StringComparison.OrdinalIgnoreCase)
            || root.Equals("HKEY_CLASSES_ROOT", StringComparison.OrdinalIgnoreCase))
        {
            var candidates = new List<string?>
            {
                $@"HKEY_LOCAL_MACHINE\{machineClassesPrefix}\{subPath}"
            };
            if (!string.IsNullOrWhiteSpace(userContext?.Sid))
            {
                candidates.Add($@"HKEY_USERS\{userContext.Sid}\{userClassesPrefix}\{subPath}");
            }

            return candidates;
        }

        if (root.Equals("HKLM", StringComparison.OrdinalIgnoreCase)
            || root.Equals("HKEY_LOCAL_MACHINE", StringComparison.OrdinalIgnoreCase))
        {
            return subPath.StartsWith(machineClassesPrefix, StringComparison.OrdinalIgnoreCase)
                ? [$@"HKEY_LOCAL_MACHINE\{subPath}"]
                : [];
        }

        if (root.Equals("HKCU", StringComparison.OrdinalIgnoreCase)
            || root.Equals("HKEY_CURRENT_USER", StringComparison.OrdinalIgnoreCase))
        {
            return subPath.StartsWith(userClassesPrefix, StringComparison.OrdinalIgnoreCase)
                   && !string.IsNullOrWhiteSpace(userContext?.Sid)
                ? [$@"HKEY_USERS\{userContext.Sid}\{subPath}"]
                : [];
        }

        if (root.Equals("HKU", StringComparison.OrdinalIgnoreCase)
            || root.Equals("HKEY_USERS", StringComparison.OrdinalIgnoreCase))
        {
            var userSeparator = subPath.IndexOf('\\');
            if (userSeparator <= 0
                || !string.Equals(subPath[..userSeparator], userContext?.Sid, StringComparison.OrdinalIgnoreCase))
            {
                return [];
            }

            var userRelativePath = subPath[(userSeparator + 1)..];
            return userRelativePath.StartsWith(userClassesPrefix, StringComparison.OrdinalIgnoreCase)
                ? [$@"HKEY_USERS\{subPath}"]
                : [];
        }

        return [];
    }

    private async Task SyncEnhanceMenuStateAsync(
        string relativeGroupPath,
        XElement itemElement,
        bool enable,
        BackendUserContext userContext,
        CancellationToken cancellationToken)
    {
        // Re-read only this classic registration family. A regular snapshot also
        // discovers unrelated classic/packaged menus and initializes their state.
        var sourcePath = itemElement.Attribute("KeyName") is not null
            ? $@"{relativeGroupPath}\shell"
            : $@"{relativeGroupPath}\shellex\ContextMenuHandlers";
        var roots = CreateShellSceneRoots(DetermineCategoryFromPath(sourcePath), relativeGroupPath,
                RegistryRootInstanceScope.MachineAndFrontendUser)
            .Where(root => string.Equals(root.StableRelativePath, sourcePath, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var snapshot = EnumerateEntries(roots, userContext).ToArray();
        var states = await _stateStore.LoadAsync(cancellationToken);
        var matchingEntry = FindEnhanceMenuEntry(snapshot, relativeGroupPath, itemElement);

        if (enable)
        {
            if (matchingEntry is not null)
            {
                var state = GetOrCreateState(states, matchingEntry);
                state.IsPendingApproval = false;
                state.IsDeleted = false;
                state.SuppressNextDetection = true;
                state.DesiredEnabled = matchingEntry.IsEnabled;
                state.ObservedEnabled = matchingEntry.IsEnabled;
                state.BackupFilePath = null;
                state.DeletedAtUtc = null;
                state.UpdatedAtUtc = DateTimeOffset.UtcNow;
                await _stateStore.SaveAsync(states, cancellationToken);
            }

            return;
        }

        var removed = false;
        foreach (var state in states.Values
                     .Where(state => IsMatchingEnhanceMenuState(state, relativeGroupPath, itemElement))
                     .ToList())
        {
            state.IsPendingApproval = false;
            state.SuppressNextDetection = false;
            state.IsDeleted = false;
            state.BackupFilePath = null;
            state.DeletedAtUtc = null;
            state.DesiredEnabled = null;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;

            if (matchingEntry is null)
            {
                states.Remove(state.Id);
                removed = true;
            }
        }

        if (!removed && matchingEntry is not null)
        {
            var state = GetOrCreateState(states, matchingEntry);
            state.IsPendingApproval = false;
            state.SuppressNextDetection = false;
            state.DesiredEnabled = matchingEntry.IsEnabled;
            state.ObservedEnabled = matchingEntry.IsEnabled;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        await _stateStore.SaveAsync(states, cancellationToken);
    }

    private static ContextMenuEntry? FindEnhanceMenuEntry(
        IEnumerable<ContextMenuEntry> snapshot,
        string relativeGroupPath,
        XElement itemElement)
    {
        if (itemElement.Attribute("KeyName") is not null)
        {
            var keyName = itemElement.Attribute("KeyName")?.Value?.Trim();
            if (string.IsNullOrWhiteSpace(keyName))
            {
                return null;
            }

            return snapshot.FirstOrDefault(entry =>
                entry.EntryKind == ContextMenuEntryKind.ShellVerb
                && string.Equals(entry.SourceRootPath, $@"{relativeGroupPath}\shell", StringComparison.OrdinalIgnoreCase)
                && string.Equals(entry.KeyName, keyName, StringComparison.OrdinalIgnoreCase));
        }

        var guidText = itemElement.Element("Guid")?.Value?.Trim();
        if (!Guid.TryParse(guidText, out var guid))
        {
            return null;
        }

        return snapshot.FirstOrDefault(entry =>
            entry.EntryKind == ContextMenuEntryKind.ShellExtension
            && string.Equals(entry.SourceRootPath, $@"{relativeGroupPath}\shellex\ContextMenuHandlers", StringComparison.OrdinalIgnoreCase)
            && Guid.TryParse(entry.HandlerClsid, out var handlerGuid)
            && handlerGuid == guid);
    }

    private static bool IsMatchingEnhanceMenuState(
        PersistedContextMenuState state,
        string relativeGroupPath,
        XElement itemElement)
    {
        if (itemElement.Attribute("KeyName") is not null)
        {
            var keyName = itemElement.Attribute("KeyName")?.Value?.Trim();
            return state.EntryKind == ContextMenuEntryKind.ShellVerb
                   && string.Equals(state.SourceRootPath, $@"{relativeGroupPath}\shell", StringComparison.OrdinalIgnoreCase)
                   && string.Equals(state.KeyName, keyName, StringComparison.OrdinalIgnoreCase);
        }

        var guidText = itemElement.Element("Guid")?.Value?.Trim();
        return state.EntryKind == ContextMenuEntryKind.ShellExtension
               && string.Equals(state.SourceRootPath, $@"{relativeGroupPath}\shellex\ContextMenuHandlers", StringComparison.OrdinalIgnoreCase)
               && Guid.TryParse(guidText, out var expectedGuid)
               && Guid.TryParse(state.HandlerClsid, out var stateGuid)
               && expectedGuid == stateGuid;
    }

    /// <summary>
    /// Gets registry Protection Setting Async.
    /// </summary>
    public async Task<PipeResponse> GetRegistryProtectionSettingAsync(
        BackendUserContext? userContext,
        CancellationToken cancellationToken)
    {
        await _registryProtectionTransitionGate.WaitAsync(cancellationToken);
        try
        {
            BackendProtectionSettings? settings = null;
            string? settingsError = null;
            try
            {
                settings = await _protectionSettingsStore.LoadAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                settingsError = $"The local protection commit record could not be read: {ex.Message}";
            }

            var observation = ObserveRegistryProtectionState(userContext);
            var details = observation.Errors
                .Concat(settingsError is null ? [] : [settingsError])
                .ToArray();
            var detailText = details.Length == 0
                ? string.Empty
                : $" {string.Join(" ", details)}";
            await _logger.LogOperationAsync(
                $"RegistryProtectionStateObserved: PhysicalState={observation.State}, PersistedValue={settings?.LockNewContextMenuItems.ToString() ?? "Unknown"}, ApplicableTargetCount={observation.ApplicableTargetCount}, TargetCount={observation.TargetCount}, Errors={string.Join(" | ", details)}.",
                CancellationToken.None);

            return new PipeResponse
            {
                Success = true,
                Message = $"Physical registry protection state: {observation.State}.{detailText}",
                RegistryProtectionEnabled = settings?.LockNewContextMenuItems,
                RegistryProtectionState = observation.State
            };
        }
        finally
        {
            _registryProtectionTransitionGate.Release();
        }
    }

    /// <summary>
    /// Sets registry Protection Setting Async.
    /// </summary>
    public async Task<PipeResponse> SetRegistryProtectionSettingAsync(bool enable, BackendUserContext? userContext, CancellationToken cancellationToken)
    {
        await _registryProtectionTransitionGate.WaitAsync(cancellationToken);
        try
        {
            var stableRootPaths = MonitoredRoots
                .Select(static root => root.StableRelativePath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var intendedTargetCount = stableRootPaths.Length * 2;
            var frontendSid = userContext?.Sid;

            await _logger.LogOperationAsync(
                $"RegistryProtectionTransitionStarted: RequestedEnabled={enable}, FrontendSid={frontendSid ?? "<missing>"}, TargetCount={intendedTargetCount}.",
                CancellationToken.None);

            BackendProtectionSettings settings;
            try
            {
                settings = await _protectionSettingsStore.LoadAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await _logger.LogOperationAsync(
                    $"RegistryProtectionTransitionCompleted: RequestedEnabled={enable}, Succeeded=false, VerifiedTargetCount=0, FailedTargetCount=0, PersistedValue=Unknown, SettingsSaveAttempted=false, SettingsSaveSucceeded=false, RollbackAttempted=false, RollbackSucceeded=NotApplicable, Exception={ex}",
                    CancellationToken.None);
                var physicalState = ObserveRegistryProtectionState(userContext);
                return new PipeResponse
                {
                    Success = false,
                    ErrorCode = PipeErrorCodes.RegistryProtectionTransitionFailed,
                    Message = $"Registry protection settings could not be loaded: {ex.Message}",
                    RegistryProtectionEnabled = null,
                    RegistryProtectionState = physicalState.State
                };
            }

            if (!TryValidateRegistryProtectionUserContext(userContext, out var userContextError))
            {
                await _logger.LogOperationAsync(
                    $"RegistryProtectionTransitionCompleted: RequestedEnabled={enable}, Succeeded=false, VerifiedTargetCount=0, FailedTargetCount={intendedTargetCount}, PersistedValue={settings.LockNewContextMenuItems}, SettingsSaveAttempted=false, SettingsSaveSucceeded=false, RollbackAttempted=false, RollbackSucceeded=NotApplicable, Exception={userContextError}",
                    CancellationToken.None);
                return new PipeResponse
                {
                    Success = false,
                    ErrorCode = PipeErrorCodes.RegistryProtectionTransitionFailed,
                    Message = userContextError,
                    RegistryProtectionEnabled = settings.LockNewContextMenuItems,
                    RegistryProtectionState = RegistryProtectionState.Unknown
                };
            }

            var targets = CreateRegistryProtectionTargets(stableRootPaths, frontendSid!);
            var transition = new RegistryProtectionTransition(
                _registryProtectionTargetAccessor,
                _protectionSettingsStore);
            var result = await transition.ExecuteAsync(enable, settings, targets);

            foreach (var target in result.Targets.Where(static target => !target.Converged || target.RollbackSucceeded == false))
            {
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"RegistryProtectionTargetFailed: Hive={target.Target.HiveName}, RegistryPath={target.Target.RegistryPath}, RequestedEnabled={enable}, PreviousObservedState={target.PreviousProtectionState}, PostObservedState={target.ObservedProtectionState}, ApplyResult={(target.ApplyAttempted ? target.ApplySucceeded ? "Success" : "Failed" : "NotRequired")}, VerificationResult={(target.VerificationSucceeded ? "Success" : "Failed")}, Exception={target.Error ?? "<none>"}, RollbackAttempted={target.RollbackAttempted}, RollbackSucceeded={target.RollbackSucceeded?.ToString() ?? "NotApplicable"}, RollbackException={target.RollbackError ?? "<none>"}.",
                    CancellationToken.None);
            }

            var physicalObservation = ObserveRegistryProtectionState(userContext);
            var hasApplicableTargets = physicalObservation.ApplicableTargetCount > 0;
            var physicalStateMatchesRequest = !hasApplicableTargets
                || physicalObservation.State == (enable ? RegistryProtectionState.Enabled : RegistryProtectionState.Disabled);
            var succeeded = result.Succeeded && physicalStateMatchesRequest;
            var message = result.Succeeded
                ? physicalStateMatchesRequest
                    ? "Registry protection setting updated and verified."
                    : $"Registry protection could not be confirmed after the transition. Physical state is {physicalObservation.State}. {string.Join(" ", physicalObservation.Errors)}"
                : BuildRegistryProtectionFailureMessage(result);

            await _logger.LogOperationAsync(
                $"RegistryProtectionTransitionCompleted: RequestedEnabled={enable}, Succeeded={succeeded}, TransitionSucceeded={result.Succeeded}, PhysicalState={physicalObservation.State}, VerifiedTargetCount={result.VerifiedTargetCount}, FailedTargetCount={result.FailedTargetCount}, PersistedValue={result.PersistedValue}, SettingsSaveAttempted={result.SettingsSaveAttempted}, SettingsSaveSucceeded={result.SettingsSaveSucceeded}, RollbackAttempted={result.RollbackAttempted}, RollbackSucceeded={result.RollbackSucceeded?.ToString() ?? "NotApplicable"}, SettingsSaveException={result.SettingsSaveError ?? "<none>"}, PhysicalObservationErrors={string.Join(" | ", physicalObservation.Errors)}.",
                CancellationToken.None);

            return new PipeResponse
            {
                Success = succeeded,
                ErrorCode = succeeded ? null : PipeErrorCodes.RegistryProtectionTransitionFailed,
                Message = message,
                RegistryProtectionEnabled = result.PersistedValue,
                RegistryProtectionState = physicalObservation.State
            };
        }
        finally
        {
            _registryProtectionTransitionGate.Release();
        }
    }

    private (RegistryProtectionState State, int ApplicableTargetCount, int TargetCount, IReadOnlyList<string> Errors)
        ObserveRegistryProtectionState(BackendUserContext? userContext)
    {
        if (!TryValidateRegistryProtectionUserContext(userContext, out var contextError))
        {
            return (RegistryProtectionState.Unknown, 0, 0, [contextError]);
        }

        var stableRootPaths = MonitoredRoots
            .Select(static root => root.StableRelativePath)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var targets = CreateRegistryProtectionTargets(stableRootPaths, userContext!.Sid);
        var states = new List<RegistryProtectionObservedState>();
        var errors = new List<string>();

        foreach (var target in targets)
        {
            RegistryProtectionObservation observation;
            try
            {
                observation = _registryProtectionTargetAccessor.Observe(target);
            }
            catch (Exception ex)
            {
                errors.Add($"{target.RegistryPath}: {ex.GetType().Name}: {ex.Message}");
                continue;
            }

            if (!observation.Exists)
            {
                continue;
            }

            if (observation.AclState is null
                || observation.AclState.State == RegistryProtectionObservedState.Unknown)
            {
                errors.Add($"{target.RegistryPath}: ACL state is unavailable.");
                continue;
            }

            states.Add(observation.AclState.State);
        }

        RegistryProtectionState state;
        if (errors.Count > 0)
        {
            state = RegistryProtectionState.Unknown;
        }
        else if (states.Count == 0 || states.All(static state => state == RegistryProtectionObservedState.Disabled))
        {
            state = RegistryProtectionState.Disabled;
        }
        else if (states.All(static state => state == RegistryProtectionObservedState.Enabled))
        {
            state = RegistryProtectionState.Enabled;
        }
        else
        {
            state = RegistryProtectionState.Partial;
        }

        return (state, states.Count, targets.Count, errors);
    }

    private static bool TryValidateRegistryProtectionUserContext(
        BackendUserContext? userContext,
        out string error)
    {
        if (userContext is null || string.IsNullOrWhiteSpace(userContext.Sid))
        {
            error = "Registry protection could not be changed because the frontend user context is not available.";
            return false;
        }

        try
        {
            _ = new SecurityIdentifier(userContext.Sid);
            using var userHive = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
            if (userHive is null)
            {
                error = $"Registry protection could not be changed because the registry hive for frontend user {userContext.Sid} is not loaded.";
                return false;
            }

            error = string.Empty;
            return true;
        }
        catch (Exception ex)
        {
            error = $"Registry protection could not resolve frontend user hive {userContext.Sid}: {ex.Message}";
            return false;
        }
    }

    private static IReadOnlyList<RegistryProtectionTarget> CreateRegistryProtectionTargets(
        IEnumerable<string> stableRootPaths,
        string frontendSid)
    {
        var targets = new List<RegistryProtectionTarget>();
        foreach (var relativePath in stableRootPaths)
        {
            targets.Add(new RegistryProtectionTarget(
                RegistryHive.LocalMachine,
                $@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{relativePath}",
                $@"SOFTWARE\Classes\{relativePath}"));
            targets.Add(new RegistryProtectionTarget(
                RegistryHive.Users,
                $@"HKEY_USERS\{frontendSid}\Software\Classes\{relativePath}",
                $@"{frontendSid}\Software\Classes\{relativePath}"));
        }

        return targets;
    }

    private static string BuildRegistryProtectionFailureMessage(RegistryProtectionTransitionResult result)
    {
        var diagnostics = result.Targets
            .Where(static target => !target.Converged || target.RollbackSucceeded == false)
            .Select(target =>
                $"{target.Target.RegistryPath}: {target.Error ?? "did not converge"}"
                + (target.RollbackSucceeded == false
                    ? $" Rollback failed: {target.RollbackError ?? "verification failed"}"
                    : string.Empty))
            .ToList();

        if (!string.IsNullOrWhiteSpace(result.SettingsSaveError))
        {
            diagnostics.Add($"Protection setting persistence failed: {result.SettingsSaveError}");
        }

        return diagnostics.Count == 0
            ? "Registry protection did not converge; the persisted setting was not changed."
            : $"Registry protection did not converge. Persisted value remains {result.PersistedValue}.{Environment.NewLine}{string.Join(Environment.NewLine, diagnostics)}";
    }

    /// <summary>
    /// Deletes item Async.
    /// </summary>
    public async Task<PipeResponse> DeleteItemAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null,
        ContextMenuEntry? fallbackItem = null)
        => await RunPersistentStateOperationAsync(
            () => DeleteItemCoreAsync(itemId, cancellationToken, userContext, fallbackItem),
            cancellationToken);

    public async Task<PipeResponse> DeleteFileTypeBatchItemAsync(
        ContextMenuEntry expected, CancellationToken cancellationToken, BackendUserContext? userContext,
        Guid? operationId = null)
        => await RunPersistentStateOperationAsync(async () =>
        {
            if (userContext is null || expected.Category != ContextMenuCategory.File
                || string.IsNullOrWhiteSpace(expected.FileTypeBatchFingerprint)
                || string.IsNullOrWhiteSpace(expected.BackendRegistryPath))
                return CreateFailure("The batch target has no authenticated physical source.", expected,
                    PipeErrorCodes.RegistryMutationVerificationFailed);
            var marker = GetFileTypeBatchMarkerIndex(expected.Id);
            if (marker < 0 || !string.Equals(expected.Id,
                    GetFileTypeBatchPhysicalId(expected.Id[..marker], expected.BackendRegistryPath),
                    StringComparison.OrdinalIgnoreCase))
                return CreateFailure("The batch target has no valid physical identity.", expected,
                    PipeErrorCodes.RegistryMutationVerificationFailed);
            var states = await _stateStore.LoadAsync(cancellationToken);
            if (states.TryGetValue(expected.Id, out var oldState) && oldState.IsDeleted)
                return CreateFailure("A recovery record already owns this physical source; refresh and resolve it first.",
                    expected, PipeErrorCodes.RegistryMutationRollbackConflict);
            var current = (await FindEntriesByIdAsync(expected.Id, cancellationToken, userContext))
                .FirstOrDefault(candidate => string.Equals(candidate.BackendRegistryPath,
                    expected.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));
            if (current is null || current.EntryKind != expected.EntryKind
                || !string.Equals(current.KeyName, expected.KeyName, StringComparison.Ordinal)
                || !string.Equals(current.CommandText, expected.CommandText, StringComparison.Ordinal)
                || !string.Equals(current.HandlerClsid, expected.HandlerClsid, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(ReadFileTypeBatchFingerprint(current.BackendRegistryPath),
                    expected.FileTypeBatchFingerprint, StringComparison.Ordinal))
                return CreateFailure("The selected registration changed after discovery; refresh before deleting.",
                    expected, PipeErrorCodes.RegistryMutationVerificationFailed);
            await _logger.LogAsync($"FileTypeBatchDeleteStarted: OperationId={operationId}, Sid={DiagnosticLogFormatter.FormatSid(userContext)}, PhysicalSource={current.BackendRegistryPath}, Match={expected.FileTypeBatchMatchKind}.", cancellationToken);
            var result = await DeleteItemCoreAsync(expected.Id, cancellationToken, userContext, null,
                current with { FileTypeBatchFingerprint = expected.FileTypeBatchFingerprint },
                expected.FileTypeBatchFingerprint);
            await _logger.LogAsync($"FileTypeBatchDeleteCompleted: OperationId={operationId}, Sid={DiagnosticLogFormatter.FormatSid(userContext)}, PhysicalSource={current.BackendRegistryPath}, Success={result.Success}, ErrorCode={result.ErrorCode ?? "<none>"}.", CancellationToken.None);
            return result;
        }, cancellationToken);

    public async Task<PipeResponse> GetFileTypeBatchItemStateAsync(
        ContextMenuEntry expected, CancellationToken cancellationToken, BackendUserContext? userContext)
        => await RunPersistentStateOperationAsync(async () =>
        {
            if (userContext is null || string.IsNullOrWhiteSpace(expected.BackendRegistryPath)
                || !IsAuthenticatedFileTypeBatchSource(expected.BackendRegistryPath, userContext))
                return CreateFailure("The authenticated physical source is unavailable.", expected);
            var states = await _stateStore.LoadAsync(cancellationToken);
            if (states.TryGetValue(expected.Id, out var state) && state.IsDeleted
                && string.Equals(state.BackendRegistryPath, expected.BackendRegistryPath, StringComparison.OrdinalIgnoreCase))
            {
                using var present = OpenRegistryKey(expected.BackendRegistryPath, writable: false);
                if (present is not null)
                    return CreateFailure("The deleted path was recreated while its recovery record remains.",
                        state.ToDeletedEntry(), PipeErrorCodes.RegistryMutationRollbackConflict);
                return new PipeResponse { Success = true, Item = state.ToDeletedEntry(), Message = "Recoverable deletion confirmed." };
            }
            var current = (await FindEntriesByIdAsync(expected.Id, cancellationToken, userContext))
                .FirstOrDefault(candidate => string.Equals(candidate.BackendRegistryPath,
                    expected.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));
            return new PipeResponse { Success = true, Item = current is null ? null : current with
            {
                FileTypeBatchFingerprint = ReadFileTypeBatchFingerprint(current.BackendRegistryPath)
            }, Message = current is null ? "The physical source is missing without a recovery record." : "Physical source loaded." };
        }, cancellationToken);

    private async Task<PipeResponse> DeleteItemCoreAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext,
        ContextMenuEntry? fallbackItem,
        ContextMenuEntry? resolvedItem = null,
        string? expectedFingerprint = null)
    {
        if (string.Equals(itemId, RecycleBinPinToStartMutation.Id, StringComparison.OrdinalIgnoreCase))
            return CreateFailure("The synthetic Pin to Start item only supports the enabled switch.");
        var item = resolvedItem;
        if (item is null)
        {
            var snapshot = await GetSnapshotAsync(cancellationToken, userContext);
            item = snapshot.FirstOrDefault(entry => string.Equals(entry.Id, itemId, StringComparison.OrdinalIgnoreCase));
        }
        if (item is null)
        {
            item = TryUseSceneFallbackItem(itemId, fallbackItem);
        }

        var states = await _stateStore.LoadAsync(cancellationToken);
        var persistedState = states.GetValueOrDefault(itemId);

        if (item is null && persistedState is null)
        {
            item = await TryFindEntryByIdAsync(itemId, cancellationToken, userContext);
            if (item is null)
            {
                return CreateFailure($"Menu item '{itemId}' was not found.");
            }
        }

        if (item is not null && item.IsDeleted)
        {
            return CreateFailure($"Menu item '{item.DisplayName}' is already deleted.", item);
        }

        if (item?.IsWindows11ContextMenu == true)
        {
            return CreateFailure("Packaged Windows 11 menu declarations cannot be deleted as registry keys. Keep the item disabled instead.", item);
        }

        if (item is not null && !item.IsPresentInRegistry)
        {
            return await RemoveMissingItemStateAsync(item, cancellationToken);
        }

        var deleteTarget = item ?? (persistedState is null ? null : CreateMinimalEntry(itemId, persistedState));
        if (deleteTarget is not null && IsProtectedFileTypeDeleteItem(deleteTarget))
        {
            return CreateFailure(
                $"'{deleteTarget.DisplayName}' is a protected file-type verb and cannot be deleted. Disable it instead.",
                deleteTarget);
        }

        string? deleteRegistryPath = null;
        string? exportedBackupPath = null;
        var registryDeleted = false;
        try
        {
            var backendRegistryPath = item?.BackendRegistryPath ?? persistedState?.BackendRegistryPath;
            if (string.IsNullOrWhiteSpace(backendRegistryPath))
            {
                return CreateFailure($"Cannot delete '{itemId}': registry path is unknown.");
            }

            deleteRegistryPath = backendRegistryPath;
            if (expectedFingerprint is not null && !string.Equals(
                    ReadFileTypeBatchFingerprint(backendRegistryPath), expectedFingerprint, StringComparison.Ordinal))
                return CreateFailure("The selected registration changed after discovery; refresh before deleting.",
                    item, PipeErrorCodes.RegistryMutationVerificationFailed);
            var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync(
                "DeleteItem", [backendRegistryPath], cancellationToken, userContext);
            if (preflight is not null)
            {
                return preflight;
            }

            var backupFilePath = await _backupService.ExportKeyAsync(backendRegistryPath, cancellationToken);
            exportedBackupPath = backupFilePath;
            if (expectedFingerprint is not null && !string.Equals(
                    ReadFileTypeBatchFingerprint(backendRegistryPath), expectedFingerprint, StringComparison.Ordinal))
            {
                _backupService.DeleteBackupFile(backupFilePath);
                return CreateFailure("The selected registration changed during backup; no deletion was attempted.",
                    item, PipeErrorCodes.RegistryMutationVerificationFailed);
            }
            _logger.LogFireAndForget($"ClassicDeleteStarted: ItemId={itemId}, BackendRegistryPath={backendRegistryPath}, BackupFilePath={backupFilePath}.");
            DeleteRegistryKeyTree(backendRegistryPath);
            using (var deletionVerification = OpenRegistryKey(backendRegistryPath, writable: false))
            {
                if (deletionVerification is not null)
                {
                    throw new ProtectedRegistryMutationException(
                        PipeErrorCodes.RegistryMutationVerificationFailed,
                        "The registry item still exists after deletion.");
                }
            }
            registryDeleted = true;

            var state = GetOrCreateState(states, item ?? CreateMinimalEntry(itemId, persistedState!));
            state.DesiredEnabled = null;
            state.IsDeleted = true;
            state.IsPendingApproval = false;
            state.BackupFilePath = backupFilePath;
            state.DeletedAtUtc = DateTimeOffset.UtcNow;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            NotifyAssociationsChangedBestEffort("DeleteItem");

            _logger.LogFireAndForget($"Deleted {state.DisplayName} with backup {backupFilePath}.");

            var refreshed = CreateVirtualEntry(state, null, ContextMenuChangeKind.None, null);

            return new PipeResponse
            {
                Success = true,
                Message = $"Deleted {state.DisplayName}.",
                Item = refreshed
            };
        }
        catch (Exception ex)
        {
            var displayName = item?.DisplayName ?? persistedState?.DisplayName ?? itemId;
            var rollback = new ShellVerbRollbackResult(false, true, false, null);
            if (registryDeleted && deleteRegistryPath is not null && exportedBackupPath is not null)
            {
                try
                {
                    using var concurrentKey = OpenRegistryKey(deleteRegistryPath, writable: false);
                    if (concurrentKey is not null)
                    {
                        rollback = new ShellVerbRollbackResult(true, false, true, "The deleted path was recreated by another process.");
                    }
                    else
                    {
                        await _backupService.RestoreBackupAsync(exportedBackupPath, CancellationToken.None);
                        using var restored = OpenRegistryKey(deleteRegistryPath, writable: false);
                        rollback = new ShellVerbRollbackResult(
                            true,
                            restored is not null,
                            false,
                            restored is null ? "The restored key could not be verified." : null);
                    }
                }
                catch (Exception rollbackException)
                {
                    rollback = new ShellVerbRollbackResult(true, false, false, rollbackException.Message);
                }
            }
            await _logger.LogAsync(RuntimeLogLevel.Warning, $"Failed to delete {displayName}: BackendRegistryPath={deleteRegistryPath}; Exception={ex}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}; RollbackError={rollback.Error ?? "<none>"}.", CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The deleted registry key could not be restored safely."
                    : registryDeleted
                        ? $"{ex.Message} The deletion was rolled back and verified."
                        : ex.Message,
                item,
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : registryDeleted
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : ex is ProtectedRegistryMutationException mutationException
                            ? mutationException.ErrorCode
                            : PipeErrorCodes.RegistryMutationVerificationFailed);
        }
    }

    internal async Task<IReadOnlyList<ContextMenuEntry>> FindEntriesByIdAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
    {
        var markerIndex = GetFileTypeBatchMarkerIndex(itemId);
        var logicalId = markerIndex < 0 ? itemId : itemId[..markerIndex];
        var separatorIndex = logicalId.LastIndexOf('|');
        if (separatorIndex < 0)
        {
            return [];
        }

        var stableRelativePath = logicalId[..separatorIndex];
        var keyName = logicalId[(separatorIndex + 1)..];
        var candidates = new List<ContextMenuEntry>();
        var category = DetermineCategoryFromPath(stableRelativePath);
        var entryKind = stableRelativePath.Contains(@"\shellex\", StringComparison.OrdinalIgnoreCase)
            ? ContextMenuEntryKind.ShellExtension
            : ContextMenuEntryKind.ShellVerb;
        var physicalRootPaths = GetPhysicalSourceRootPaths(stableRelativePath, entryKind);

        var scope = userContext is null
            ? RegistryRootInstanceScope.AllKnownInstances
            : RegistryRootInstanceScope.MachineAndFrontendUser;

        using var frontendClasses = OpenFrontendClassesForMetadata(userContext);
        var frontendClassesRoot = frontendClasses?.ClassesRoot;
        foreach (var instance in EnumerateRootInstances(scope, userContext))
        {
            foreach (var physicalRootPath in physicalRootPaths)
            {
                using var baseKey = instance.OpenBaseKey(physicalRootPath);
                if (baseKey is null)
                {
                    continue;
                }

                using var itemKey = baseKey.OpenSubKey(keyName, writable: false);
                if (itemKey is null)
                {
                    continue;
                }

                var defaultValue = itemKey.GetValue(null)?.ToString();
                var handlerClsid = entryKind == ContextMenuEntryKind.ShellExtension
                    ? ResolveShellExtensionHandlerClsid(keyName, defaultValue)
                    : null;
                var displayName = ResolveDisplayName(
                    new RegistryRootDescriptor(category, stableRelativePath, entryKind),
                    itemKey,
                    keyName,
                    defaultValue,
                    handlerClsid,
                    userContext,
                    frontendClassesRoot);
                var editableText = entryKind == ContextMenuEntryKind.ShellVerb
                    ? ResolveEditableText(itemKey, defaultValue)
                    : null;
                using var commandKey = entryKind == ContextMenuEntryKind.ShellVerb
                    ? itemKey.OpenSubKey("command", writable: false)
                    : null;
                var commandText = commandKey?.GetValue(null)?.ToString();
                var canEditCommandText = entryKind == ContextMenuEntryKind.ShellVerb
                    && CanEditCommandText(itemKey, commandKey);

                var (iconPath, iconIndex) = entryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellMetadataResolver.ResolveVerbIcon(itemKey, commandText, userContext, frontendClassesRoot),
                    ContextMenuEntryKind.ShellExtension => ShellMetadataResolver.ResolveShellExtensionIcon(handlerClsid, userContext, frontendClassesRoot),
                    _ => (null, 0)
                };

                var filePath = entryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellMetadataResolver.ResolveVerbFilePath(itemKey, commandText, userContext, frontendClassesRoot),
                    ContextMenuEntryKind.ShellExtension => ShellMetadataResolver.ResolveShellExtensionFilePath(handlerClsid, userContext, frontendClassesRoot),
                    _ => null
                };

                iconPath = GuidMetadataCatalog.NormalizeCandidatePath(iconPath, filePath);

                var effectiveRelativePath = $@"{physicalRootPath}\{keyName}";
                var isEnabled = entryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellVerbVisibility.IsEnabled(itemKey),
                    ContextMenuEntryKind.ShellExtension => !IsDisabledContextMenuHandlersPath(effectiveRelativePath),
                    _ => true
                };

                candidates.Add(new ContextMenuEntry
                {
                    Id = itemId,
                    Category = category,
                    EntryKind = entryKind,
                    KeyName = keyName,
                    DisplayName = displayName,
                    EditableText = editableText,
                    RegistryPath = effectiveRelativePath,
                    BackendRegistryPath = instance.ComposeAbsolutePath(effectiveRelativePath),
                    SourceRootPath = stableRelativePath,
                    CommandText = commandText,
                    CanEditCommandText = canEditCommandText,
                    CanToggle = entryKind != ContextMenuEntryKind.ShellExtension
                        || SupportsClassicShellExtensionContainerToggle(effectiveRelativePath),
                    CanManageSubMenuItems = entryKind == ContextMenuEntryKind.ShellVerb && HasManageableSubMenuItems(itemKey, instance.ComposeAbsolutePath(effectiveRelativePath)),
                    HandlerClsid = handlerClsid,
                    IconPath = iconPath,
                    IconIndex = iconIndex,
                    FilePath = filePath,
                    OnlyWithShift = entryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("Extended") is not null,
                    OnlyInExplorer = entryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("OnlyInBrowserWindow") is not null,
                    NoWorkingDirectory = entryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("NoWorkingDirectory") is not null,
                    NeverDefault = entryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("NeverDefault") is not null,
                    ShowAsDisabledIfHidden = entryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("ShowAsDisabledIfHidden") is not null,
                    IsEnabled = isEnabled,
                    IsPresentInRegistry = true,
                    Notes = BuildNotes(entryKind, commandText, handlerClsid)
                });
            }
        }

        await Task.CompletedTask;
        return markerIndex < 0 ? candidates : candidates
            .Where(candidate => string.Equals(GetFileTypeBatchPhysicalId(logicalId, candidate.BackendRegistryPath),
                itemId, StringComparison.OrdinalIgnoreCase)).ToArray();
    }

    private async Task<ContextMenuEntry?> TryFindEntryByIdAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => SelectPreferredDeleteCandidate(
            await FindEntriesByIdAsync(itemId, cancellationToken, userContext));

    internal static IReadOnlyList<string> GetPhysicalSourceRootPaths(
        string stableRelativePath,
        ContextMenuEntryKind entryKind)
    {
        if (entryKind != ContextMenuEntryKind.ShellExtension)
        {
            return [stableRelativePath];
        }

        var activeRootPath = stableRelativePath.Replace(
            @"\shellex\-ContextMenuHandlers",
            @"\shellex\ContextMenuHandlers",
            StringComparison.OrdinalIgnoreCase);
        var disabledRootPath = activeRootPath.Replace(
            @"\shellex\ContextMenuHandlers",
            @"\shellex\-ContextMenuHandlers",
            StringComparison.OrdinalIgnoreCase);

        return string.Equals(activeRootPath, disabledRootPath, StringComparison.OrdinalIgnoreCase)
            ? [stableRelativePath]
            : [activeRootPath, disabledRootPath];
    }

    internal static ShellVerbMutationReconciliation ReconcileShellVerbMutation(
        ContextMenuEntry item,
        IReadOnlyList<ContextMenuEntry> physicalCandidates,
        ContextMenuEntry? refreshedLogicalEntry,
        bool requestedEnabled)
    {
        var matchingPhysicalCandidates = physicalCandidates
            .Where(candidate => candidate.EntryKind == ContextMenuEntryKind.ShellVerb
                                && string.Equals(candidate.Id, item.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var targetPathExists = matchingPhysicalCandidates.Any(candidate =>
            string.Equals(candidate.BackendRegistryPath, item.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));
        var mismatchedPhysicalPaths = matchingPhysicalCandidates
            .Where(candidate => string.Equals(candidate.BackendRegistryPath, item.BackendRegistryPath, StringComparison.OrdinalIgnoreCase)
                                && candidate.IsEnabled != requestedEnabled)
            .Select(static candidate => candidate.BackendRegistryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var logicalRepresentsTarget = refreshedLogicalEntry is not null
                                      && string.Equals(
                                          refreshedLogicalEntry.BackendRegistryPath,
                                          item.BackendRegistryPath,
                                          StringComparison.OrdinalIgnoreCase);
        var logicalMatchesRequest = !logicalRepresentsTarget || refreshedLogicalEntry!.IsEnabled == requestedEnabled;
        var failureReason = matchingPhysicalCandidates.Length == 0
            ? "No physical shell-verb candidate was found after mutation."
            : !targetPathExists
                ? "The physical shell-verb path targeted by the mutation no longer exists."
                : mismatchedPhysicalPaths.Length > 0
                    ? "One or more physical shell-verb candidates do not match the requested visibility state."
                    : !logicalMatchesRequest
                        ? "The refreshed logical candidate does not match the requested visibility state."
                        : null;
        var physicalEntry = matchingPhysicalCandidates.FirstOrDefault(candidate =>
            string.Equals(candidate.BackendRegistryPath, item.BackendRegistryPath, StringComparison.OrdinalIgnoreCase));
        var entry = logicalRepresentsTarget ? refreshedLogicalEntry : physicalEntry;

        return new ShellVerbMutationReconciliation(
            entry,
            matchingPhysicalCandidates.Length,
            refreshedLogicalEntry is null ? 0 : 1,
            targetPathExists,
            mismatchedPhysicalPaths,
            requestedEnabled,
            physicalEntry?.IsEnabled,
            refreshedLogicalEntry is null && physicalEntry is not null,
            failureReason);
    }

    internal static ShellExtensionMutationReconciliation ReconcileShellExtensionMutation(
        ContextMenuEntry item,
        IReadOnlyList<ContextMenuEntry> physicalCandidates,
        ContextMenuEntry? refreshedLogicalEntry,
        bool requestedEnabled)
    {
        var matchingPhysicalCandidates = physicalCandidates
            .Where(candidate => candidate.EntryKind == ContextMenuEntryKind.ShellExtension
                                && string.Equals(candidate.Id, item.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();
        var expectedTargetPath = GetSiblingContextMenuHandlersPath(item.BackendRegistryPath, requestedEnabled);
        var targetPathExists = matchingPhysicalCandidates.Any(candidate =>
            string.Equals(candidate.BackendRegistryPath, expectedTargetPath, StringComparison.OrdinalIgnoreCase));
        var mismatchedPhysicalPaths = matchingPhysicalCandidates
            .Where(candidate => candidate.IsEnabled != requestedEnabled)
            .Select(static candidate => candidate.BackendRegistryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        string[] handlerMismatchedPaths = string.IsNullOrWhiteSpace(item.HandlerClsid)
            ? []
            : matchingPhysicalCandidates
                .Where(candidate => !string.Equals(candidate.HandlerClsid, item.HandlerClsid, StringComparison.OrdinalIgnoreCase))
                .Select(static candidate => candidate.BackendRegistryPath)
                .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
                .ToArray();
        var activePaths = matchingPhysicalCandidates
            .Where(static candidate => candidate.IsEnabled)
            .Select(static candidate => candidate.BackendRegistryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var disabledPaths = matchingPhysicalCandidates
            .Where(static candidate => !candidate.IsEnabled)
            .Select(static candidate => candidate.BackendRegistryPath)
            .OrderBy(static path => path, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        var logicalMatchesRequest = refreshedLogicalEntry is null || refreshedLogicalEntry.IsEnabled == requestedEnabled;
        var failureReason = matchingPhysicalCandidates.Length == 0
            ? "No physical Shell Extension candidate was found after mutation."
            : !targetPathExists
                ? "The expected active or disabled Shell Extension destination does not exist after mutation."
                : mismatchedPhysicalPaths.Length > 0
                    ? "One or more physical Shell Extension candidates do not match the requested state."
                    : handlerMismatchedPaths.Length > 0
                        ? "One or more physical Shell Extension candidates no longer match the requested handler identity."
                        : !logicalMatchesRequest
                            ? "The refreshed logical candidate does not match the requested state."
                            : null;
        var physicalEntry = SelectPreferredDeleteCandidate(matchingPhysicalCandidates);
        var entry = refreshedLogicalEntry ?? physicalEntry;

        return new ShellExtensionMutationReconciliation(
            entry,
            matchingPhysicalCandidates.Length,
            refreshedLogicalEntry is null ? 0 : 1,
            targetPathExists,
            mismatchedPhysicalPaths,
            handlerMismatchedPaths,
            activePaths,
            disabledPaths,
            requestedEnabled,
            physicalEntry?.IsEnabled,
            refreshedLogicalEntry is null && physicalEntry is not null,
            failureReason);
    }

    internal sealed record ShellVerbMutationReconciliation(
        ContextMenuEntry? Entry,
        int MatchingPhysicalCandidateCount,
        int MatchingLogicalCandidateCount,
        bool TargetPathExists,
        IReadOnlyList<string> MismatchedPhysicalPaths,
        bool DesiredEnabled,
        bool? ObservedEnabled,
        bool UsedPhysicalSourceFallback,
        string? FailureReason)
    {
        public bool IsVerified => FailureReason is null && Entry is not null;

        public string MismatchedPhysicalPathsText => MismatchedPhysicalPaths.Count == 0
            ? "<none>"
            : string.Join(";", MismatchedPhysicalPaths);
    }

    internal sealed record ShellExtensionMutationReconciliation(
        ContextMenuEntry? Entry,
        int MatchingPhysicalCandidateCount,
        int MatchingLogicalCandidateCount,
        bool TargetPathExists,
        IReadOnlyList<string> MismatchedPhysicalPaths,
        IReadOnlyList<string> HandlerMismatchedPaths,
        IReadOnlyList<string> ActivePaths,
        IReadOnlyList<string> DisabledPaths,
        bool DesiredEnabled,
        bool? ObservedEnabled,
        bool UsedPhysicalSourceFallback,
        string? FailureReason)
    {
        public bool IsVerified => FailureReason is null && Entry is not null;

        public string MismatchedPhysicalPathsText => FormatPaths(MismatchedPhysicalPaths);

        public string HandlerMismatchedPathsText => FormatPaths(HandlerMismatchedPaths);

        public string ActivePathsText => FormatPaths(ActivePaths);

        public string DisabledPathsText => FormatPaths(DisabledPaths);

        private static string FormatPaths(IReadOnlyList<string> paths)
            => paths.Count == 0 ? "<none>" : string.Join(";", paths);
    }

    private async Task<PipeResponse> RemoveMissingItemStateAsync(ContextMenuEntry item, CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (states.Remove(item.Id))
        {
            PruneTransientStates(states);
            await _stateStore.SaveAsync(states, cancellationToken);
        }

        await _logger.LogAsync($"Removed missing item {item.DisplayName} from the catalog state.", cancellationToken);

        return new PipeResponse
        {
            Success = true,
            Message = $"Removed missing item {item.DisplayName} from the list.",
            Item = null
        };
    }

    private async Task<PipeResponse> RemovePendingApprovalItemAsync(
        ContextMenuEntry? item,
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        if (item is not null && item.IsPresentInRegistry && !item.IsDeleted)
        {
            return await DeleteItemCoreAsync(itemId, cancellationToken, userContext, null, item);
        }

        return await RemovePendingApprovalStateAsync(itemId, cancellationToken);
    }

    private async Task<PipeResponse> RemovePendingApprovalStateAsync(string itemId, CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (!states.TryGetValue(itemId, out var state))
        {
            return new PipeResponse
            {
                Success = true,
                Message = $"Approval item '{itemId}' is no longer present."
            };
        }

        var displayName = state.DisplayName;
        var deletedEntry = state.ToDeletedEntry();
        var shouldRemoveState = !state.IsDeleted && string.IsNullOrWhiteSpace(state.BackupFilePath);

        if (shouldRemoveState)
        {
            states.Remove(itemId);
        }
        else
        {
            state.IsPendingApproval = false;
            state.SuppressNextDetection = false;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        PruneTransientStates(states);
        await _stateStore.SaveAsync(states, cancellationToken);
        await _logger.LogAsync($"Removed {displayName} from the approval queue.", cancellationToken);

        return new PipeResponse
        {
            Success = true,
            Message = $"Removed {displayName} from the approval queue.",
            Item = shouldRemoveState ? null : deletedEntry with { IsPendingApproval = false }
        };
    }

    /// <summary>
    /// Executes undo Delete Async.
    /// </summary>
    public async Task<PipeResponse> UndoDeleteAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => UndoDeleteCoreAsync(itemId, cancellationToken, userContext),
            cancellationToken);

    private async Task<PipeResponse> UndoDeleteCoreAsync(
        string itemId,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (!states.TryGetValue(itemId, out var state) || !state.IsDeleted || string.IsNullOrWhiteSpace(state.BackupFilePath))
        {
            return CreateFailure($"No backup was found for '{itemId}'.");
        }

        if (GetFileTypeBatchMarkerIndex(itemId) >= 0
            && (userContext is null || !IsAuthenticatedFileTypeBatchSource(state.BackendRegistryPath, userContext)))
            return CreateFailure("The batch recovery source does not belong to the authenticated user.");

        var restoredRegistry = false;
        string? restoredFingerprint = null;
        try
        {
            if (RuntimePaths.PackageKind == RuntimePackageKind.Portable
                && (!_stateStore.IsCurrentHostIdentityVerified || !_backupService.IsCurrentHostBackupPath(state.BackupFilePath)))
            {
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"BackupRestoreBlockedForeignHost: ItemId={itemId}, BackupFilePath={state.BackupFilePath}, StateStoreHostVerified={_stateStore.IsCurrentHostIdentityVerified}.",
                    cancellationToken);
                return CreateFailure(
                    "This backup belongs to a different Windows installation or user profile and cannot be restored safely.",
                    state.ToDeletedEntry("The backup file belongs to a different Windows installation or user profile."));
            }

            using (var existing = OpenRegistryKey(state.BackendRegistryPath, writable: false))
            {
                if (existing is not null)
                {
                    return CreateFailure(
                        "The deleted registry path was recreated externally, so its backup was not imported.",
                        state.ToDeletedEntry(),
                        PipeErrorCodes.RegistryMutationRollbackConflict);
                }
            }

            var backupFilePath = state.BackupFilePath;
            await _backupService.RestoreBackupAsync(backupFilePath, cancellationToken);
            using (var restored = OpenRegistryKey(state.BackendRegistryPath, writable: false)
                   ?? throw new ProtectedRegistryMutationException(
                       PipeErrorCodes.RegistryMutationVerificationFailed,
                       "The restored registry key could not be verified."))
            {
                restoredFingerprint = ComputeRegistryKeyTreeFingerprint(restored);
            }
            restoredRegistry = true;
            var refreshed = await TryFindEntryByIdAsync(itemId, cancellationToken, userContext);

            state.IsDeleted = false;
            state.BackupFilePath = null;
            state.DeletedAtUtc = null;
            state.IsPendingApproval = false;
            state.SuppressNextDetection = true;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            state.DesiredEnabled = state.ObservedEnabled;
            PruneTransientStates(states);
            await _stateStore.SaveAsync(states, cancellationToken);
            try
            {
                _backupService.DeleteBackupFile(backupFilePath);
            }
            catch (Exception cleanupException)
            {
                _logger.LogFireAndForget(
                    RuntimeLogLevel.Warning,
                    $"RestoredBackupCleanupFailed: ItemId={itemId}, BackupFilePath={backupFilePath}, Exception={cleanupException}");
            }
            NotifyAssociationsChangedBestEffort("UndoDelete");
            _logger.LogFireAndForget($"Restored deleted item {state.DisplayName}.");

            return new PipeResponse
            {
                Success = true,
                Message = refreshed is not null
                    ? $"Restored {refreshed.DisplayName}."
                    : $"The backup for {state.DisplayName} was restored, but the item could not be re-read.",
                Item = refreshed
            };
        }
        catch (Exception ex)
        {
            var rollback = new ShellVerbRollbackResult(false, true, false, null);
            if (restoredRegistry && restoredFingerprint is not null)
            {
                try
                {
                    using var current = OpenRegistryKey(state.BackendRegistryPath, writable: false);
                    if (current is null)
                    {
                        rollback = new ShellVerbRollbackResult(true, true, false, null);
                    }
                    else if (!string.Equals(ComputeRegistryKeyTreeFingerprint(current), restoredFingerprint, StringComparison.Ordinal))
                    {
                        rollback = new ShellVerbRollbackResult(true, false, true, "The restored key was externally modified.");
                    }
                    else
                    {
                        current.Dispose();
                        DeleteRegistryKeyTree(state.BackendRegistryPath);
                        using var verification = OpenRegistryKey(state.BackendRegistryPath, writable: false);
                        rollback = new ShellVerbRollbackResult(
                            true,
                            verification is null,
                            false,
                            verification is null ? null : "The restored key still exists after rollback.");
                    }
                }
                catch (Exception rollbackException)
                {
                    rollback = new ShellVerbRollbackResult(true, false, false, rollbackException.Message);
                }
            }
            await _logger.LogAsync($"Failed to restore {state.DisplayName}: {ex.Message}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}; RollbackError={rollback.Error ?? "<none>"}.", CancellationToken.None);
            return CreateFailure(
                rollback.Conflict || !rollback.Succeeded
                    ? $"{ex.Message} The restored key could not be removed safely."
                    : restoredRegistry
                        ? $"{ex.Message} The restore was rolled back and verified."
                        : ex.Message,
                state.ToDeletedEntry(),
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : restoredRegistry
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : null);
        }
    }

    /// <summary>
    /// Executes purge Deleted Item Async.
    /// </summary>
    public async Task<PipeResponse> PurgeDeletedItemAsync(string itemId, CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(
            () => PurgeDeletedItemCoreAsync(itemId, cancellationToken),
            cancellationToken);

    private async Task<PipeResponse> PurgeDeletedItemCoreAsync(string itemId, CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (!states.TryGetValue(itemId, out var state) || !state.IsDeleted)
        {
            return CreateFailure($"Deleted item '{itemId}' was not found.");
        }

        try
        {
            var backupFilePath = state.BackupFilePath;
            states.Remove(itemId);
            await _stateStore.SaveAsync(states, cancellationToken);
            try
            {
                _backupService.DeleteBackupFile(backupFilePath);
            }
            catch (Exception cleanupException)
            {
                _logger.LogFireAndForget(
                    RuntimeLogLevel.Warning,
                    $"PurgedBackupCleanupFailed: ItemId={itemId}, BackupFilePath={backupFilePath ?? "<none>"}, Exception={cleanupException}");
            }
            await _logger.LogAsync($"Permanently removed backup for {state.DisplayName}.", cancellationToken);

            return new PipeResponse
            {
                Success = true,
                Message = $"Permanently removed {state.DisplayName}."
            };
        }
        catch (Exception ex)
        {
            await _logger.LogAsync($"Failed to permanently remove {state.DisplayName}: {ex.Message}", cancellationToken);
            return CreateFailure(ex.Message, state.ToDeletedEntry());
        }
    }

    public Task<PipeResponse> PurgeDeletedItemsAsync(DeletedItemsPurgeRequest request,
        CancellationToken cancellationToken, BackendUserContext? userContext)
        => RunPersistentStateOperationAsync(async () =>
        {
            if (userContext is null) return CreateFailure("The authenticated user is unavailable.");
            using var hive = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
            if (hive is null) return CreateFailure("The frontend user's registry hive is not loaded.");
            if (!Enum.IsDefined(request.Category) || request.Items is null || request.Items.Count > 4096
                || request.Items.Any(item => item is null || string.IsNullOrWhiteSpace(item.Id))
                || request.Items.Select(item => item.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() != request.Items.Count)
                return CreateFailure("The deleted item selection is invalid.");

            var states = await _stateStore.LoadAsync(cancellationToken);
            var selected = new List<PersistedContextMenuState>();
            var skipped = new List<string>();
            foreach (var expected in request.Items)
            {
                if (!states.TryGetValue(expected.Id, out var state) || !state.IsDeleted
                    || state.DeletedAtUtc != expected.DeletedAtUtc || state.IsWindows11ContextMenu
                    || GetFileTypeBatchMarkerIndex(state.Id) >= 0
                    || !MonitoredStableRootPaths.Contains(state.SourceRootPath)
                    || !(state.Category == request.Category || request.Category == ContextMenuCategory.DesktopBackground
                        && state.Category == ContextMenuCategory.DirectoryBackground
                        && state.SourceRootPath.StartsWith(@"Directory\Background\", StringComparison.OrdinalIgnoreCase)))
                {
                    skipped.Add(expected.Id);
                    continue;
                }
                if (!IsAuthenticatedClassesPath(state.BackendRegistryPath, userContext))
                    return CreateFailure("A selected recovery record does not belong to the authenticated source.");
                if (!string.IsNullOrWhiteSpace(state.BackupFilePath) && !_backupService.IsCurrentHostBackupPath(state.BackupFilePath))
                    return CreateFailure("A selected backup is outside the current host's backup directory.");
                selected.Add(state);
            }
            foreach (var state in selected) states.Remove(state.Id);
            if (selected.Count > 0)
            {
                await _stateStore.SaveAsync(states, cancellationToken);
                if (!_stateStore.IsCurrentHostIdentityVerified)
                    return CreateFailure("The state database could not be committed for the current host.");
            }
            // No cancellation after the durable commit: finish cleanup and report its outcome.
            var cleanupFailed = new List<string>();
            foreach (var state in selected)
            {
                try
                {
                    _backupService.DeleteBackupFile(state.BackupFilePath);
                    if (!string.IsNullOrWhiteSpace(state.BackupFilePath))
                    {
                        try
                        {
                            _ = File.GetAttributes(state.BackupFilePath);
                            throw new IOException("The purged backup still exists.");
                        }
                        catch (FileNotFoundException) { }
                        catch (DirectoryNotFoundException) { }
                    }
                }
                catch (Exception ex)
                {
                    cleanupFailed.Add(state.Id);
                    _logger.LogFireAndForget(RuntimeLogLevel.Warning, $"PurgedBackupCleanupFailed: ItemId={state.Id}, Exception={ex}");
                }
            }
            return new PipeResponse { Success = true, Message = "Deleted item selection processed.",
                DeletedItemsPurge = new DeletedItemsPurgeResult
                {
                    PurgedItems = selected.Select(state => new DeletedItemReference(state.Id, state.DeletedAtUtc)).ToArray(),
                    SkippedItemIds = skipped,
                    BackupCleanupFailedItemIds = cleanupFailed
                } };
        }, cancellationToken);

    private static bool IsAuthenticatedClassesPath(string path, BackendUserContext context) =>
        path.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase)
        || path.StartsWith($@"HKEY_USERS\{context.Sid}\Software\Classes\", StringComparison.OrdinalIgnoreCase);

    public async Task<PipeResponse> ResetStateDatabaseAsync(CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(async () =>
        {
            var states = await _stateStore.LoadAsync(cancellationToken);
            if (states.Values.Any(state => state.DocumentIconRepair is { } repair
                && (repair.Backups is null || repair.Backups.Count > 0)))
                return new PipeResponse { Success = false,
                    ErrorCode = PipeErrorCodes.DocumentIconRepairMustRestore,
                    Message = "Turn off document icon repair before resetting the state database, so its original icon settings can be restored." };
            await _stateStore.ResetAsync(cancellationToken);
            _backupService.ClearCurrentHostBackups();

            await _logger.LogAsync(
                "ContextMenuStateDatabaseReset: Next complete user-context snapshots will rebuild regular and WPS baselines.",
                cancellationToken);

            return new PipeResponse
            {
                Success = true,
                Message = "The local state database and deleted backups were reset."
            };
        }, cancellationToken);

    /// <summary>
    /// Executes mark Item Pending Approval Async.
    /// </summary>
    public async Task MarkItemPendingApprovalAsync(ContextMenuEntry item, CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(
            () => MarkItemPendingApprovalCoreAsync(item, cancellationToken),
            cancellationToken);

    private async Task MarkItemPendingApprovalCoreAsync(ContextMenuEntry item, CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        var state = GetOrCreateState(states, item);
        state.IsPendingApproval = true;
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _stateStore.SaveAsync(states, cancellationToken);
    }

    /// <summary>
    /// Executes quarantine New Item Async.
    /// </summary>
    public async Task<ContextMenuEntry> QuarantineNewItemAsync(ContextMenuEntry item, CancellationToken cancellationToken, BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => QuarantineNewItemCoreAsync(item, cancellationToken, userContext),
            cancellationToken);

    private async Task<ContextMenuEntry> QuarantineNewItemCoreAsync(
        ContextMenuEntry item,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        if (!(await GetInterceptionSettingsAsync(cancellationToken)).NewMenuItems) return item;

        // Use the same transactional mutation engine as a manual toggle. The
        // visibility provenance and approval marker share one state-store commit,
        // so quarantine cannot leave a partially committed registry/state pair.
        var mutation = await ApplyDesiredStateCoreAsync(
            item.Id,
            enable: false,
            cancellationToken,
            userContext,
            item,
            markPendingApproval: true,
            pendingApprovalChangeKind: ContextMenuChangeKind.Added);
        if (!mutation.Success)
        {
            throw new ShellVerbMutationException(
                mutation.ErrorCode ?? PipeErrorCodes.RegistryMutationVerificationFailed,
                mutation.Message);
        }

        _logger.LogFireAndForget($"Quarantined new menu item pending approval: {item.DisplayName} ({item.RegistryPath}).");

        return mutation.Item ?? item with { IsEnabled = false, IsPendingApproval = true };
    }

    /// <summary>
    /// Reconciles runtime disabled-to-enabled transitions selected by the
    /// monitor. The caller must pass only items that were observed disabled in
    /// the preceding settled runtime snapshot and are enabled now. This keeps
    /// startup/offline drift in the Modified workflow required by rule 5.
    /// </summary>
    public async Task<DisabledStateReconciliationResult> ReconcilePersistedDisabledItemsAsync(
        IReadOnlyList<ContextMenuEntry> snapshot,
        CancellationToken cancellationToken,
        BackendUserContext? userContext = null)
        => await RunPersistentStateOperationAsync(
            () => ReconcilePersistedDisabledItemsCoreAsync(snapshot, cancellationToken, userContext),
            cancellationToken);

    private async Task<DisabledStateReconciliationResult> ReconcilePersistedDisabledItemsCoreAsync(
        IReadOnlyList<ContextMenuEntry> snapshot,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        var reconciledItemIds = new List<string>();
        var failedItemIds = new List<string>();
        foreach (var entry in snapshot.Where(static e => e.IsPresentInRegistry && !e.IsDeleted))
        {
            if (!states.TryGetValue(entry.Id, out var state))
            {
                continue;
            }

            if (!ContextMenuChangeClassifier.ShouldReconcileDisabledState(entry, state))
            {
                continue;
            }

            try
            {
                await _logger.LogAsync(
                    $"DesiredStateDriftDetected: ItemId={entry.Id}, DesiredEnabled=False, ObservedEnabled=True.",
                    cancellationToken);

                var response = await ApplyDesiredStateCoreAsync(
                    entry.Id,
                    enable: false,
                    cancellationToken,
                    userContext,
                    entry);
                if (!response.Success)
                {
                    throw new ShellVerbMutationException(
                        response.ErrorCode ?? PipeErrorCodes.RegistryMutationVerificationFailed,
                        response.Message);
                }

                reconciledItemIds.Add(entry.Id);

                await _logger.LogAsync(
                    $"DesiredStateReconciled: ItemId={entry.Id}, Result=Disabled, Reason=ExternalReenableOrRecreation.",
                    cancellationToken);
            }
            catch (Exception ex)
            {
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"DesiredStateReconciliationFailed: ItemId={entry.Id}, EntryKind={entry.EntryKind}, HandlerClsid={entry.HandlerClsid ?? "<none>"}, RequestedEnabled=False, RegistryPath={entry.RegistryPath}, BackendRegistryPath={entry.BackendRegistryPath}, Exception={ex.Message}.",
                    cancellationToken);
                failedItemIds.Add(entry.Id);
            }
        }

        return new DisabledStateReconciliationResult(
            reconciledItemIds.Count > 0,
            reconciledItemIds,
            failedItemIds);
    }
    /// <summary>
    /// Executes log Consistency Summary Async.
    /// </summary>
    public async Task<int> LogConsistencySummaryAsync(CancellationToken cancellationToken)
    {
        var inconsistencies = (await GetReadOnlySnapshotAsync(cancellationToken)).Count(static entry => entry.HasConsistencyIssue);
        await _logger.LogAsync($"Consistency check complete. Inconsistent items: {inconsistencies}.", cancellationToken);
        return inconsistencies;
    }

    /// <summary>
    /// Attempts to consume Suppressed Detection Async.
    /// </summary>
    public async Task<bool> TryConsumeSuppressedDetectionAsync(string itemId, CancellationToken cancellationToken)
        => await RunPersistentStateOperationAsync(
            () => TryConsumeSuppressedDetectionCoreAsync(itemId, cancellationToken),
            cancellationToken);

    private async Task<bool> TryConsumeSuppressedDetectionCoreAsync(string itemId, CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (!states.TryGetValue(itemId, out var state) || !state.SuppressNextDetection)
        {
            return false;
        }

        state.SuppressNextDetection = false;
        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        await _stateStore.SaveAsync(states, cancellationToken);
        return true;
    }

    private async Task<IReadOnlyList<ContextMenuEntry>> EnumerateActualEntriesAsync(CancellationToken cancellationToken, BackendUserContext? userContext = null, bool includeWindows11 = true)
    {
        var results = new List<ContextMenuEntry>();
        if (userContext is null) MenuDiscoveryCoverage.MarkIncomplete();
        // Regular monitoring is scoped to the frontend/interactive user. A
        // service-side snapshot without that context sees only HKLM and cannot
        // establish or prune a user baseline.
        foreach (var item in EnumerateEntries(
                     MonitoredRoots.Select(static root => root with
                     {
                         InstanceScope = RegistryRootInstanceScope.MachineAndFrontendUser
                     }), userContext))
        {
            results.Add(item);
        }

        if (TryCreateRecycleBinPinToHomeEntry() is { } recycleBinPinToHomeEntry)
        {
            results.Add(recycleBinPinToHomeEntry);
        }

        if (userContext is not null)
        {
            var states = await _stateStore.LoadAsync(cancellationToken);
            var handler = _recycleBinPinToStart.GetMachineHandler();
            if (handler is not null && TryGetFrontendSid(userContext, out var sid)
                && _recycleBinPinToStart.IsManagedDisabled(sid, handler,
                    FindRecycleBinPinToStartProvenance(states.GetValueOrDefault(RecycleBinPinToStartMutation.Id), sid)))
            {
                // These two physical keys are an implementation of one synthetic
                // projection, not two newly discovered ordinary menu items.
                results.RemoveAll(entry =>
                    string.Equals(entry.BackendRegistryPath, RecycleBinPinToStartMutation.FolderPath(sid), StringComparison.OrdinalIgnoreCase)
                    || string.Equals(entry.BackendRegistryPath, RecycleBinPinToStartMutation.DirectoryPath(sid), StringComparison.OrdinalIgnoreCase));
            }
            if (TryCreateRecycleBinPinToStartEntry(userContext, states.GetValueOrDefault(RecycleBinPinToStartMutation.Id)) is { } pinToStart)
                results.Add(pinToStart);
        }

        if (includeWindows11 && _windows11Catalog.IsSupported)
        {
            results.AddRange(await _windows11Catalog.EnumerateEntriesAsync(cancellationToken, userContext));
        }

        return results;
    }

    private async Task<PipeResponse> AcknowledgeWpsOfficeSyntheticStateAsync(
        string itemId,
        ContextMenuEntry? item,
        CancellationToken cancellationToken)
    {
        var states = await _stateStore.LoadAsync(cancellationToken);
        if (item is not null)
        {
            var state = GetOrCreateState(states, item);
            state.IsPendingApproval = false;
            state.SuppressNextDetection = false;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            await _logger.LogAsync($"Acknowledged WPS Office co-existence finding: {item.DisplayName} ({item.Id}).", cancellationToken);
            return new PipeResponse
            {
                Success = true,
                Message = $"Acknowledged {item.DisplayName}."
            };
        }

        if (states.TryGetValue(itemId, out var existing))
        {
            existing.IsPendingApproval = false;
            existing.SuppressNextDetection = false;
            existing.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await _stateStore.SaveAsync(states, cancellationToken);
            await _logger.LogAsync($"Acknowledged WPS Office co-existence finding: {existing.DisplayName} ({existing.Id}).", cancellationToken);
        }
        else
        {
            await _logger.LogAsync(
                RuntimeLogLevel.Warning,
                $"WPS Office co-existence finding state was missing during acknowledgement: {itemId}.",
                cancellationToken);
        }

        return new PipeResponse
        {
            Success = true,
            Message = $"Acknowledged WPS Office co-existence finding '{itemId}'."
        };
    }

    private static string DocumentIconRepairStateId(string sid) => "internal:document-icon-repair|" + sid;

    public Task<OfficeSuiteCoexistenceStatus> GetOfficeSuiteCoexistenceStatusAsync(
        BackendUserContext? userContext, CancellationToken cancellationToken)
        => RunPersistentStateOperationAsync(async () =>
        {
            var status = _officeCoexistenceDetector.Detect(userContext);
            if (userContext is null) return status with { IsDocumentIconRepairEnabled = null };
            var states = await _stateStore.LoadAsync(cancellationToken);
            var record = states.GetValueOrDefault(DocumentIconRepairStateId(userContext.Sid));
            if (record is not null && record.DocumentIconRepair is null)
                throw new InvalidDataException("The document icon recovery record is incomplete.");
            var repair = record?.DocumentIconRepair;
            if (repair is not null && (repair.Backups is null || !repair.Enabled && repair.Backups.Count > 0))
                throw new InvalidDataException("The document icon recovery record is inconsistent.");
            if (repair is not null && !string.Equals(repair.UserSid, userContext.Sid, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The document icon recovery record belongs to another user.");
            using var user = Registry.Users.OpenSubKey($@"{userContext.Sid}\Software\Classes")
                ?? throw new IOException("The frontend user's registry is unavailable.");
            using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes")!;
            var applied = false;
            try { applied = DocumentIconRepairMutation.IsHealthy(user, machine); }
            catch (Exception ex) { _logger.LogFireAndForget($"WpsDocumentIconRepairReadBackFailed: Sid={userContext.Sid}, Error={ex.Message}."); }
            return status with { IsDocumentIconRepairEnabled = repair?.Enabled ?? applied,
                IsDocumentIconRepairApplied = applied, CanRestoreDocumentIcons = repair is { Enabled: true } && repair.Backups.Count > 0 };
        }, cancellationToken);

    public async Task<PipeResponse> SetDocumentIconRepairAsync(
        BackendUserContext userContext,
        bool enable,
        CancellationToken cancellationToken)
    {
        return await RunPersistentStateOperationAsync(async () =>
        {
            var states = await _stateStore.LoadAsync(cancellationToken);
            var id = DocumentIconRepairStateId(userContext.Sid);
            var previous = states.GetValueOrDefault(id);
            var repair = previous?.DocumentIconRepair;
            if (previous is not null && repair is null)
                throw new InvalidDataException("The document icon recovery record is incomplete.");
            if (repair is not null && (repair.Backups is null || !repair.Enabled && repair.Backups.Count > 0))
                throw new InvalidDataException("The document icon recovery record is inconsistent.");
            if (repair is not null && !string.Equals(repair.UserSid, userContext.Sid, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The document icon recovery record belongs to another user.");
            if (!enable && (repair is null || !repair.Enabled))
            {
                using var currentUser = Registry.Users.OpenSubKey($@"{userContext.Sid}\Software\Classes")
                    ?? throw new IOException("The frontend user's registry is unavailable.");
                using var currentMachine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes")!;
                var healthy = DocumentIconRepairMutation.IsHealthy(currentUser, currentMachine);
                states[id] = new PersistedContextMenuState { Id = id, SourceRootPath = "internal:document-icon-repair",
                    DocumentIconRepair = new() { UserSid = userContext.Sid, Enabled = false } };
                await _stateStore.SaveAsync(states, cancellationToken);
                return new PipeResponse { Success = true, Message = "Document icon repair disabled; current icons were preserved.",
                    OfficeSuiteCoexistence = _officeCoexistenceDetector.Detect(userContext) with
                    { IsDocumentIconRepairEnabled = false, IsDocumentIconRepairApplied = healthy,
                        CanRestoreDocumentIcons = false } };
            }
            if (enable && repair?.Enabled != true && !_officeCoexistenceDetector.Detect(userContext).IsCoexistenceActive)
                throw new DocumentIconRepairException(PipeErrorCodes.DocumentIconRepairUnavailable,
                    "WPS/Microsoft Office co-existence is not active.");
            using var user = Registry.Users.OpenSubKey($@"{userContext.Sid}\Software\Classes", writable: true)
                ?? throw new IOException("The frontend user's registry is unavailable.");
            using var machine = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes")!;
            if (repair?.Enabled != true)
                repair = new PersistedDocumentIconRepair { UserSid = userContext.Sid,
                    Backups = DocumentIconRepairMutation.Capture(user, machine) };
            var mutation = new DocumentIconRepairMutation(user, machine, repair.Backups, enable);
            // Persist originals before the first physical change. An interrupted
            // enable retains its recovery record; Disable can safely finish undo.
            if (enable && previous?.DocumentIconRepair?.Enabled != true)
            {
                states[id] = new PersistedContextMenuState { Id = id, SourceRootPath = "internal:document-icon-repair",
                    DocumentIconRepair = repair };
                await _stateStore.SaveAsync(states, cancellationToken);
            }
            try
            {
                mutation.Apply(user);
                if (enable && !DocumentIconRepairMutation.IsApplied(user, machine, repair.Backups))
                    throw new IOException("The document icon repair could not be confirmed.");
                if (!enable)
                {
                    states[id] = new PersistedContextMenuState { Id = id, SourceRootPath = "internal:document-icon-repair",
                        DocumentIconRepair = new() { UserSid = userContext.Sid, Enabled = false } };
                    await _stateStore.SaveAsync(states, CancellationToken.None);
                }
            }
            catch
            {
                var rolledBack = mutation.TryRollback(_logger);
                if (rolledBack && previous is null) states.Remove(id);
                else states[id] = previous ?? new PersistedContextMenuState { Id = id,
                    SourceRootPath = "internal:document-icon-repair", DocumentIconRepair = repair };
                try { await _stateStore.SaveAsync(states, CancellationToken.None); }
                catch (Exception ex) { _logger.LogFireAndForget($"WpsDocumentIconRecoverySaveFailed: Sid={userContext.Sid}, Error={ex.Message}."); }
                throw;
            }
            await RecordUserDocumentIconRepairCoreAsync(userContext, cancellationToken);
            ShellChangeNotifier.NotifyAssociationsChanged();
            await _logger.LogAsync($"WpsDocumentIconRepairChanged: Sid={userContext.Sid}, Enabled={enable}, Originals={repair.Backups.Count}, PhysicalVerified=True.", CancellationToken.None);
            var applied = DocumentIconRepairMutation.IsHealthy(user, machine);
            return new PipeResponse { Success = true, Message = enable ? "Document icon overrides repaired." : "Original document icon settings restored.",
                OfficeSuiteCoexistence = _officeCoexistenceDetector.Detect(userContext) with
                { IsDocumentIconRepairEnabled = enable, IsDocumentIconRepairApplied = applied,
                    CanRestoreDocumentIcons = enable && repair.Backups.Count > 0 } };
        }, cancellationToken);
    }

    internal Task RecordUserDocumentIconRepairAsync(BackendUserContext userContext, CancellationToken cancellationToken)
        => RunPersistentStateOperationAsync(
            async () =>
            {
                await RecordUserDocumentIconRepairCoreAsync(userContext, cancellationToken);
                return true;
            },
            cancellationToken);

    private async Task RecordUserDocumentIconRepairCoreAsync(BackendUserContext userContext, CancellationToken cancellationToken)
    {
        var item = new ContextMenuEntry
        {
            Id = WpsOfficeDocumentIconSyntheticId,
            KeyName = "Document icons",
            DisplayName = "WPS changed document icons",
            RegistryPath = $@"HKEY_USERS\{userContext.Sid}\Software\Classes",
            BackendRegistryPath = $@"HKEY_USERS\{userContext.Sid}\Software\Classes",
            SourceRootPath = "special:wps-office-coexistence",
            IsEnabled = true,
            IsPresentInRegistry = true,
            DetectedChangeKind = ContextMenuChangeKind.WpsOfficeIconHijack
        };

        await AcknowledgeWpsOfficeSyntheticStateAsync(item.Id, item, cancellationToken);
        await _logger.LogAsync(
            $"WpsDocumentIconRepairAcknowledged: Sid={userContext.Sid}, ItemId={item.Id}. The document icon repair was explicitly changed through the frontend, so its WPS icon finding will not enter pending approval.",
            cancellationToken);
    }

    private IEnumerable<ContextMenuEntry> EnumerateEntries(IEnumerable<RegistryRootDescriptor> roots, BackendUserContext? userContext = null)
    {
        using var frontendClasses = OpenFrontendClassesForMetadata(userContext);
        foreach (var root in roots)
        {
            foreach (var item in EnumerateRoot(root, userContext, frontendClasses?.ClassesRoot))
            {
                yield return item;
            }
        }
    }

    private IEnumerable<ContextMenuEntry> EnumerateRoot(RegistryRootDescriptor root, BackendUserContext? userContext,
        RegistryKey? frontendClassesRoot)
    {
        foreach (var instance in EnumerateRootInstances(root.InstanceScope, userContext))
        {
            using var baseKey = instance.OpenBaseKey(root.RelativePath);
            if (baseKey is null)
            {
                continue;
            }

            foreach (var subKeyName in baseKey.GetSubKeyNames().OrderBy(static name => name, StringComparer.OrdinalIgnoreCase))
            {
                using var itemKey = baseKey.OpenSubKey(subKeyName, writable: false);
                if (itemKey is null)
                {
                    continue;
                }

                var defaultValue = itemKey.GetValue(null)?.ToString();
                var handlerClsid = root.EntryKind == ContextMenuEntryKind.ShellExtension
                    ? ResolveShellExtensionHandlerClsid(subKeyName, defaultValue)
                    : null;
                var displayName = ResolveDisplayName(root, itemKey, subKeyName, defaultValue, handlerClsid, userContext, frontendClassesRoot);
                var editableText = root.EntryKind == ContextMenuEntryKind.ShellVerb
                    ? ResolveEditableText(itemKey, defaultValue)
                    : null;
                var commandText = root.EntryKind == ContextMenuEntryKind.ShellVerb
                    ? itemKey.OpenSubKey("command", writable: false)?.GetValue(null)?.ToString()
                    : null;
                using var commandKey = root.EntryKind == ContextMenuEntryKind.ShellVerb
                    ? itemKey.OpenSubKey("command", writable: false)
                    : null;
                var canEditCommandText = root.EntryKind == ContextMenuEntryKind.ShellVerb
                    && CanEditCommandText(itemKey, commandKey);

                var (iconPath, iconIndex) = root.EntryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellMetadataResolver.ResolveVerbIcon(itemKey, commandText, userContext, frontendClassesRoot),
                    ContextMenuEntryKind.ShellExtension => ShellMetadataResolver.ResolveShellExtensionIcon(handlerClsid, userContext, frontendClassesRoot),
                    _ => (null, 0)
                };
                var filePath = root.EntryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellMetadataResolver.ResolveVerbFilePath(itemKey, commandText, userContext, frontendClassesRoot),
                    ContextMenuEntryKind.ShellExtension => ShellMetadataResolver.ResolveShellExtensionFilePath(handlerClsid, userContext, frontendClassesRoot),
                    _ => null
                };

                iconPath = GuidMetadataCatalog.NormalizeCandidatePath(iconPath, filePath);

                var effectiveRelativePath = $@"{root.RelativePath}\{subKeyName}";
                var isEnabled = root.EntryKind switch
                {
                    ContextMenuEntryKind.ShellVerb => ShellVerbVisibility.IsEnabled(itemKey),
                    ContextMenuEntryKind.ShellExtension => !root.IsDisabledContainer,
                    _ => true
                };

                yield return new ContextMenuEntry
                {
                    Id = $"{root.StableRelativePath}|{subKeyName}",
                    Category = root.Category,
                    EntryKind = root.EntryKind,
                    KeyName = subKeyName,
                    DisplayName = displayName,
                    EditableText = editableText,
                    RegistryPath = effectiveRelativePath,
                    BackendRegistryPath = instance.ComposeAbsolutePath(effectiveRelativePath),
                    SourceRootPath = root.StableRelativePath,
                    CommandText = commandText,
                    CanEditCommandText = canEditCommandText,
                    CanToggle = root.EntryKind != ContextMenuEntryKind.ShellExtension
                        || SupportsClassicShellExtensionContainerToggle(effectiveRelativePath),
                    CanManageSubMenuItems = root.EntryKind == ContextMenuEntryKind.ShellVerb && HasManageableSubMenuItems(itemKey, instance.ComposeAbsolutePath(effectiveRelativePath)),
                    HandlerClsid = handlerClsid,
                    IconPath = iconPath,
                    IconIndex = iconIndex,
                    FilePath = filePath,
                    OnlyWithShift = root.EntryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("Extended") is not null,
                    OnlyInExplorer = root.EntryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("OnlyInBrowserWindow") is not null,
                    NoWorkingDirectory = root.EntryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("NoWorkingDirectory") is not null,
                    NeverDefault = root.EntryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("NeverDefault") is not null,
                    ShowAsDisabledIfHidden = root.EntryKind == ContextMenuEntryKind.ShellVerb && itemKey.GetValue("ShowAsDisabledIfHidden") is not null,
                    IsEnabled = isEnabled,
                    IsPresentInRegistry = true,
                    Notes = BuildNotes(root.EntryKind, commandText, handlerClsid)
                };
            }
        }
    }

    private static string ResolveDisplayName(
        RegistryRootDescriptor root,
        RegistryKey itemKey,
        string fallbackKeyName,
        string? rawDefaultValue,
        string? handlerClsid,
        BackendUserContext? userContext,
        RegistryKey? frontendClassesRoot)
    {
        var displayName = itemKey.Name.Contains(@"\shellex\", StringComparison.OrdinalIgnoreCase)
            ? ShellMetadataResolver.ResolveShellExtensionDisplayName(fallbackKeyName, handlerClsid, rawDefaultValue, userContext, frontendClassesRoot)
            : ShellMetadataResolver.ResolveVerbDisplayName(itemKey, fallbackKeyName);

        if (itemKey.Name.Contains(@"\shellex\", StringComparison.OrdinalIgnoreCase)
            && string.Equals(displayName, fallbackKeyName, StringComparison.Ordinal)
            && Guid.TryParse(fallbackKeyName, out _)
            && !string.IsNullOrWhiteSpace(rawDefaultValue)
            && !Guid.TryParse(rawDefaultValue, out _))
        {
            displayName = rawDefaultValue;
        }

        if (root.Category == ContextMenuCategory.RecycleBin
            && root.RelativePath.EndsWith(@"\shellex\PropertySheetHandlers", StringComparison.OrdinalIgnoreCase))
        {
            displayName = "Properties";
        }

        return NormalizeDisplayName(displayName);
    }

    private IFrontendClassesRoot? OpenFrontendClassesForMetadata(BackendUserContext? userContext)
    {
        if (!_useFrontendClassesRootForMetadata) return null;
        if (userContext is null)
            throw new InvalidOperationException("The verified interactive user is required to resolve shell metadata.");
        IFrontendClassesRoot? frontendClasses = null;
        string? failure = null;
        if (_tryOpenFrontendClassesRoot is null
            || !_tryOpenFrontendClassesRoot(userContext, _logger, out frontendClasses, out failure)
            || frontendClasses is null)
        {
            throw new InvalidOperationException($"The verified interactive user's merged Classes view is unavailable: {failure ?? "no provider is configured"}");
        }
        return frontendClasses;
    }

    private static string? ResolveShellExtensionHandlerClsid(string keyName, string? defaultValue)
    {
        if (Guid.TryParse(defaultValue, out var defaultGuid))
        {
            return defaultGuid.ToString("B");
        }

        if (Guid.TryParse(keyName, out var keyGuid))
        {
            return keyGuid.ToString("B");
        }

        return string.IsNullOrWhiteSpace(defaultValue)
            ? null
            : defaultValue.Trim();
    }

    private static string NormalizeDisplayName(string? displayName)
    {
        if (string.IsNullOrWhiteSpace(displayName))
        {
            return string.Empty;
        }

        const string escapedAmpersandToken = "\uF000";
        var normalized = displayName
            .Replace("&&", escapedAmpersandToken, StringComparison.Ordinal)
            .Replace("&", string.Empty, StringComparison.Ordinal)
            .Replace(escapedAmpersandToken, "&", StringComparison.Ordinal)
            .Trim();

        return string.IsNullOrWhiteSpace(normalized)
            ? displayName.Trim()
            : normalized;
    }

    private static string? BuildNotes(ContextMenuEntryKind kind, string? commandText, string? handlerClsid)
    {
        return kind switch
        {
            ContextMenuEntryKind.ShellVerb when !string.IsNullOrWhiteSpace(commandText) => commandText,
            ContextMenuEntryKind.ShellExtension when !string.IsNullOrWhiteSpace(handlerClsid) => $"Handler CLSID: {handlerClsid}",
            _ => null
        };
    }

    private static string? GetConsistencyIssue(
        ContextMenuEntry entry,
        PersistedContextMenuState? state,
        bool hasLegacyGlobalShellExtensionBlock = false)
        => !string.IsNullOrWhiteSpace(entry.ConsistencyIssue)
            ? entry.ConsistencyIssue
            : GetLegacyGlobalShellExtensionBlockConsistencyIssue(entry, hasLegacyGlobalShellExtensionBlock)
                ?? ContextMenuChangeClassifier.GetConsistencyIssue(entry, state);

    internal static string? GetLegacyGlobalShellExtensionBlockConsistencyIssue(
        ContextMenuEntry entry,
        bool hasLegacyGlobalShellExtensionBlock)
    {
        if (!hasLegacyGlobalShellExtensionBlock
            || entry.IsWindows11ContextMenu
            || entry.EntryKind != ContextMenuEntryKind.ShellExtension
            || !entry.IsEnabled)
        {
            return null;
        }

        return "The handler CLSID is also in the legacy global Shell Extensions\\Blocked list.";
    }

    private static bool HasLegacyGlobalShellExtensionBlock(ContextMenuEntry entry)
    {
        if (entry.IsWindows11ContextMenu
            || entry.EntryKind != ContextMenuEntryKind.ShellExtension
            || !entry.IsEnabled
            || !Guid.TryParse(entry.HandlerClsid, out var handlerGuid))
        {
            return false;
        }

        try
        {
            using var blockedKey = Registry.LocalMachine.OpenSubKey(LegacyGlobalShellExtensionsBlockedPath, writable: false);
            return blockedKey?.GetValueNames()
                .Any(valueName => Guid.TryParse(valueName, out var blockedGuid) && blockedGuid == handlerGuid)
                ?? false;
        }
        catch (SecurityException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static ContextMenuChangeKind GetDetectedChangeKind(ContextMenuEntry entry, PersistedContextMenuState? state, bool hasBaseline)
        => ContextMenuChangeClassifier.GetDetectedChangeKind(entry, state, hasBaseline);

    private static string? GetDetectedChangeDetails(ContextMenuEntry entry, PersistedContextMenuState? state, ContextMenuChangeKind changeKind)
        => ContextMenuChangeClassifier.GetDetectedChangeDetails(entry, state, changeKind);

    private string? GetDeletedConsistencyIssue(PersistedContextMenuState state)
    {
        if (string.IsNullOrWhiteSpace(state.BackupFilePath) || !File.Exists(state.BackupFilePath))
        {
            return "The backup file for this deleted item is missing.";
        }

        if (RuntimePaths.PackageKind == RuntimePackageKind.Portable
            && !_backupService.IsCurrentHostBackupPath(state.BackupFilePath))
        {
            return "The backup file belongs to a different Windows installation or user profile.";
        }

        return null;
    }

    private static bool UpdateMetadata(PersistedContextMenuState state, ContextMenuEntry entry)
    {
        var dirty = false;

        dirty |= UpdateIfChanged(state.Category, entry.Category, value => state.Category = value);
        dirty |= UpdateIfChanged(state.DisplayName, entry.DisplayName, value => state.DisplayName = value);
        dirty |= UpdateIfChanged(state.EditableText, entry.EditableText, value => state.EditableText = value);
        dirty |= UpdateIfChanged(state.RegistryPath, entry.RegistryPath, value => state.RegistryPath = value);
        dirty |= UpdateIfChanged(state.BackendRegistryPath, entry.BackendRegistryPath, value => state.BackendRegistryPath = value);
        dirty |= UpdateIfChanged(state.SourceRootPath, entry.SourceRootPath, value => state.SourceRootPath = value);
        dirty |= UpdateIfChanged(state.CommandText, entry.CommandText, value => state.CommandText = value);
        dirty |= UpdateIfChanged(state.HandlerClsid, entry.HandlerClsid, value => state.HandlerClsid = value);
        dirty |= UpdateIfChanged(state.IconPath, entry.IconPath, value => state.IconPath = value);
        dirty |= UpdateIfChanged(state.IconIndex, entry.IconIndex, value => state.IconIndex = value);
        dirty |= UpdateIfChanged(state.FilePath, entry.FilePath, value => state.FilePath = value);
        dirty |= UpdateIfChanged(state.IsWindows11ContextMenu, entry.IsWindows11ContextMenu, value => state.IsWindows11ContextMenu = value);
        dirty |= UpdateIfChanged(state.Windows11SourceKind, entry.Windows11SourceKind, value => state.Windows11SourceKind = value);
        dirty |= UpdateIfChanged(state.IsProtectedSystemItem, entry.IsProtectedSystemItem, value => state.IsProtectedSystemItem = value);
        dirty |= UpdateIfChanged(state.OnlyWithShift, entry.OnlyWithShift, value => state.OnlyWithShift = value);
        dirty |= UpdateIfChanged(state.OnlyInExplorer, entry.OnlyInExplorer, value => state.OnlyInExplorer = value);
        dirty |= UpdateIfChanged(state.NoWorkingDirectory, entry.NoWorkingDirectory, value => state.NoWorkingDirectory = value);
        dirty |= UpdateIfChanged(state.NeverDefault, entry.NeverDefault, value => state.NeverDefault = value);
        dirty |= UpdateIfChanged(state.ShowAsDisabledIfHidden, entry.ShowAsDisabledIfHidden, value => state.ShowAsDisabledIfHidden = value);
        dirty |= UpdateIfChanged(state.Notes, entry.Notes, value => state.Notes = value);
        dirty |= UpdateIfChanged(state.ObservedEnabled, entry.IsEnabled, value => state.ObservedEnabled = value);

        if (dirty)
        {
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        }

        return dirty;
    }

    private static bool UpdateIfChanged<T>(T current, T updated, Action<T> setter)
    {
        if (EqualityComparer<T>.Default.Equals(current, updated))
        {
            return false;
        }

        setter(updated);
        return true;
    }

    private static ContextMenuEntry CreateVirtualEntry(
        PersistedContextMenuState state,
        string? issue,
        ContextMenuChangeKind changeKind,
        string? changeDetails)
    {
        if (state.IsDeleted)
        {
            return state.ToDeletedEntry(issue);
        }

        return new ContextMenuEntry
        {
            Id = state.Id,
            Category = state.Category,
            EntryKind = state.EntryKind,
            KeyName = state.KeyName,
            DisplayName = state.DisplayName,
            EditableText = state.EditableText,
            RegistryPath = state.RegistryPath,
            BackendRegistryPath = state.BackendRegistryPath,
            SourceRootPath = state.SourceRootPath,
            CommandText = state.CommandText,
            HandlerClsid = state.HandlerClsid,
            IconPath = state.IconPath,
            IconIndex = state.IconIndex,
            FilePath = state.FilePath,
            IsWindows11ContextMenu = state.IsWindows11ContextMenu,
            Windows11SourceKind = state.Windows11SourceKind,
            IsProtectedSystemItem = state.IsProtectedSystemItem,
            OnlyWithShift = state.OnlyWithShift,
            OnlyInExplorer = state.OnlyInExplorer,
            NoWorkingDirectory = state.NoWorkingDirectory,
            NeverDefault = state.NeverDefault,
            ShowAsDisabledIfHidden = state.ShowAsDisabledIfHidden,
            IsPresentInRegistry = false,
            IsEnabled = state.DesiredEnabled ?? true,
            Notes = state.Notes,
            IsDeleted = false,
            IsPendingApproval = state.IsPendingApproval,
            HasBackup = !string.IsNullOrWhiteSpace(state.BackupFilePath),
            DeletedAtUtc = state.DeletedAtUtc,
            DetectedChangeKind = changeKind,
            DetectedChangeDetails = changeDetails,
            HasConsistencyIssue = !string.IsNullOrWhiteSpace(issue),
            ConsistencyIssue = issue
        };
    }

    private static ContextMenuEntry CreateMinimalEntry(string itemId, PersistedContextMenuState state)
    {
        return new ContextMenuEntry
        {
            Id = itemId,
            Category = state.Category,
            EntryKind = state.EntryKind,
            KeyName = state.KeyName,
            DisplayName = state.DisplayName,
            EditableText = state.EditableText,
            RegistryPath = state.RegistryPath,
            BackendRegistryPath = state.BackendRegistryPath,
            SourceRootPath = state.SourceRootPath,
            CommandText = state.CommandText,
            HandlerClsid = state.HandlerClsid,
            IconPath = state.IconPath,
            IconIndex = state.IconIndex,
            FilePath = state.FilePath,
            IsWindows11ContextMenu = state.IsWindows11ContextMenu,
            Windows11SourceKind = state.Windows11SourceKind,
            IsProtectedSystemItem = state.IsProtectedSystemItem,
            OnlyWithShift = state.OnlyWithShift,
            OnlyInExplorer = state.OnlyInExplorer,
            NoWorkingDirectory = state.NoWorkingDirectory,
            NeverDefault = state.NeverDefault,
            ShowAsDisabledIfHidden = state.ShowAsDisabledIfHidden,
            IsPresentInRegistry = true,
            IsEnabled = state.DesiredEnabled ?? true,
            Notes = state.Notes
        };
    }

    private static PersistedContextMenuState GetOrCreateState(
        IDictionary<string, PersistedContextMenuState> states,
        ContextMenuEntry entry)
    {
        if (states.TryGetValue(entry.Id, out var existing))
        {
            UpdateMetadata(existing, entry);
            return existing;
        }

        var state = PersistedContextMenuState.FromEntry(entry);
        states[entry.Id] = state;
        return state;
    }

    private static void RecordVerifiedSwitchState(
        IDictionary<string, PersistedContextMenuState> states,
        ContextMenuEntry entry,
        bool pendingApproval,
        ContextMenuChangeKind? pendingApprovalChangeKind)
    {
        var state = GetOrCreateState(states, entry);
        state.DesiredEnabled = entry.IsEnabled;
        state.ObservedEnabled = entry.IsEnabled;
        state.IsDeleted = false;
        state.IsPendingApproval = pendingApproval;
        if (pendingApproval && pendingApprovalChangeKind is not null)
        {
            state.PendingApprovalChangeKind = pendingApprovalChangeKind.Value;
        }

        state.UpdatedAtUtc = DateTimeOffset.UtcNow;
        state.DeletedAtUtc = null;
        state.BackupFilePath = null;
    }

    private static ContextMenuEntry? TryUseSceneFallbackItem(string itemId, ContextMenuEntry? fallbackItem)
    {
        if (fallbackItem is null
            || !string.Equals(fallbackItem.Id, itemId, StringComparison.OrdinalIgnoreCase)
            || fallbackItem.IsDeleted
            || !fallbackItem.IsPresentInRegistry
            || string.IsNullOrWhiteSpace(fallbackItem.BackendRegistryPath)
            || string.IsNullOrWhiteSpace(fallbackItem.RegistryPath)
            || string.IsNullOrWhiteSpace(fallbackItem.SourceRootPath))
        {
            return null;
        }

        if (fallbackItem.EntryKind is not ContextMenuEntryKind.ShellVerb
            and not ContextMenuEntryKind.ShellExtension)
        {
            return null;
        }

        using var itemKey = OpenRegistryKey(fallbackItem.BackendRegistryPath, writable: false);
        if (itemKey is null)
        {
            return null;
        }

        if (fallbackItem.EntryKind == ContextMenuEntryKind.ShellExtension)
        {
            if (string.IsNullOrWhiteSpace(fallbackItem.HandlerClsid))
            {
                return null;
            }

            var actualHandlerClsid = ResolveShellExtensionHandlerClsid(
                fallbackItem.KeyName,
                itemKey.GetValue(null)?.ToString());

            if (!string.Equals(actualHandlerClsid, fallbackItem.HandlerClsid, StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
        }

        return fallbackItem;
    }

    internal static IReadOnlyList<ContextMenuEntry> GetStateLinkedEntries(
        IReadOnlyList<ContextMenuEntry> snapshot,
        ContextMenuEntry item)
    {
        // A classic shell extension is controlled per registration. A shared CLSID
        // is only a Windows global-block identity, never a reason to link classic
        // category switches or persisted state. Packaged Windows 11 entries retain
        // their existing global blocked-list control domain.
        if (!item.IsWindows11ContextMenu || item.Windows11SourceKind != Windows11ContextMenuSourceKind.PackagedCom
            || string.IsNullOrWhiteSpace(item.HandlerClsid))
        {
            return [item];
        }

        return snapshot
            .Where(entry => entry.IsWindows11ContextMenu
                            && entry.Windows11SourceKind == Windows11ContextMenuSourceKind.PackagedCom
                            && string.Equals(entry.HandlerClsid, item.HandlerClsid, StringComparison.OrdinalIgnoreCase))
            .Append(item)
            .GroupBy(static entry => entry.Id, StringComparer.OrdinalIgnoreCase)
            .Select(static group => group.First())
            .ToArray();
    }

    private static void PruneTransientStates(IDictionary<string, PersistedContextMenuState> states)
    {
        foreach (var staleId in states
                     .Where(static pair => ShouldPruneTransientState(pair.Value))
                     .Select(static pair => pair.Key)
                     .ToList())
        {
            states.Remove(staleId);
        }
    }

    private static bool ShouldPruneTransientState(PersistedContextMenuState state)
    {
        if (state.DocumentIconRepair is not null) return false;
        // Keep the long-lived monitoring baseline for the real monitored roots,
        // but drop neutral leftovers from scene pages or previous buggy versions
        // so they do not pollute future startup comparisons.
        if (MonitoredStableRootPaths.Contains(state.SourceRootPath))
        {
            return false;
        }

        if (state.IsWindows11ContextMenu
            || string.Equals(state.SourceRootPath, Windows11MonitoredRootPath, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        if (IsWpsOfficeSyntheticSource(state.SourceRootPath))
        {
            return false;
        }

        return !state.IsDeleted
               && !state.IsPendingApproval
               && !state.SuppressNextDetection
               && state.DesiredEnabled is null
               && string.IsNullOrWhiteSpace(state.BackupFilePath);
    }

    private static ContextMenuEntry? TryCreateRecycleBinPinToHomeEntry()
    {
        using var itemKey = OpenRegistryKey(RecycleBinPinToHomeRegistryPath, writable: false);
        if (itemKey is null)
        {
            return null;
        }

        var displayName = ShellMetadataResolver.ResolveVerbDisplayName(itemKey, "pintohome");
        if (string.IsNullOrWhiteSpace(displayName) || string.Equals(displayName, "pintohome", StringComparison.OrdinalIgnoreCase))
        {
            displayName = "RecycleBinPinToQuickAccess";
        }

        var appliesTo = itemKey.GetValue("AppliesTo")?.ToString();
        var isEnabled = !ContainsRecycleBinParsingNameExclusion(appliesTo);

        return new ContextMenuEntry
        {
            Id = RecycleBinPinToHomeId,
            Category = ContextMenuCategory.RecycleBin,
            EntryKind = ContextMenuEntryKind.ShellVerb,
            KeyName = "pintohome",
            DisplayName = NormalizeDisplayName(displayName),
            EditableText = NormalizeDisplayName(displayName),
            RegistryPath = @"Folder\shell\pintohome",
            BackendRegistryPath = RecycleBinPinToHomeRegistryPath,
            SourceRootPath = RecycleBinPinToHomeSourceRootPath,
            IsEnabled = isEnabled,
            IsPresentInRegistry = true,
            Notes = "Controls whether the Recycle Bin exposes the Folder\\shell\\pintohome verb."
        };
    }

    private ContextMenuEntry? TryCreateRecycleBinPinToStartEntry(
        BackendUserContext? userContext, PersistedContextMenuState? state)
    {
        if (userContext is null || !TryGetFrontendSid(userContext, out var sid)) return null;
        var handler = _recycleBinPinToStart.GetMachineHandler();
        if (handler is null) return null;
        return new ContextMenuEntry
        {
            Id = RecycleBinPinToStartMutation.Id,
            Category = ContextMenuCategory.RecycleBin,
            EntryKind = ContextMenuEntryKind.ShellExtension,
            KeyName = "PintoStartScreen",
            DisplayName = "RecycleBinPinToStart",
            SourceRootPath = RecycleBinPinToStartMutation.SourceRoot,
            IsEnabled = !_recycleBinPinToStart.IsManagedDisabled(sid, handler, FindRecycleBinPinToStartProvenance(state, sid)),
            IsPresentInRegistry = true,
            Notes = "Synthetic Recycle Bin projection: frontend-user Folder shadow and Directory re-registration; machine Folder handler is the source."
        };
    }

    private static bool TryGetFrontendSid(BackendUserContext userContext, out string sid)
    {
        sid = userContext.Sid;
        try
        {
            return !string.IsNullOrWhiteSpace(sid)
                   && string.Equals(new SecurityIdentifier(sid).Value, sid, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
    }

    private static PersistedRecycleBinPinToStartProvenance? FindRecycleBinPinToStartProvenance(
        PersistedContextMenuState? state, string sid)
        => state?.RecycleBinPinToStartProvenances?.FirstOrDefault(record =>
            string.Equals(record.UserSid, sid, StringComparison.OrdinalIgnoreCase));

    private async Task<PipeResponse> ApplyRecycleBinPinToStartStateAsync(
        bool enable, CancellationToken cancellationToken, BackendUserContext? userContext)
    {
        if (userContext is null || !TryGetFrontendSid(userContext, out var sid))
            return CreateFailure("The frontend user SID is required for Pin to Start.");
        var states = await _stateStore.LoadAsync(cancellationToken);
        var item = TryCreateRecycleBinPinToStartEntry(userContext, states.GetValueOrDefault(RecycleBinPinToStartMutation.Id));
        var handler = _recycleBinPinToStart.GetMachineHandler();
        if (item is null || handler is null)
            return CreateFailure("The machine PintoStartScreen handler is unavailable or invalid.");

        var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync("RecycleBinPinToStart",
            [RecycleBinPinToStartMutation.FolderPath(sid), RecycleBinPinToStartMutation.DirectoryPath(sid)], cancellationToken,
            userContext);
        if (preflight is not null) return preflight;

        var existing = FindRecycleBinPinToStartProvenance(states.GetValueOrDefault(item.Id), sid);
        try
        {
            await _recycleBinPinToStart.ExecuteAsync(enable, sid, handler, existing, async provenance =>
            {
                if (!string.Equals(_recycleBinPinToStart.GetMachineHandler(), handler, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The machine PintoStartScreen handler changed during the mutation.");
                var state = GetOrCreateState(states, item);
                state.RecycleBinPinToStartProvenances ??= [];
                state.RecycleBinPinToStartProvenances.RemoveAll(record =>
                    string.Equals(record.UserSid, sid, StringComparison.OrdinalIgnoreCase));
                if (provenance is not null) state.RecycleBinPinToStartProvenances.Add(provenance);
                state.DesiredEnabled = enable;
                state.ObservedEnabled = enable;
                state.IsDeleted = false;
                state.IsPendingApproval = false;
                state.UpdatedAtUtc = DateTimeOffset.UtcNow;
                await _stateStore.SaveAsync(states, cancellationToken);
            });
            var refreshed = TryCreateRecycleBinPinToStartEntry(userContext, states.GetValueOrDefault(item.Id))
                ?? item with { IsEnabled = enable };
            VerifiedSwitchCommitted?.Invoke(userContext, [refreshed]);
            NotifyAssociationsChangedBestEffort("RecycleBinPinToStart");
            return new PipeResponse { Success = true, Item = refreshed,
                Message = $"{(enable ? "Enabled" : "Disabled")} Pin to Start." };
        }
        catch (Exception ex)
        {
            await _logger.LogAsync($"RecycleBinPinToStart failed: {ex}", CancellationToken.None);
            return CreateFailure(ex.Message, item,
                ex is RecycleBinPinToStartMutationException mutation
                    ? mutation.RollbackConflict ? PipeErrorCodes.RegistryMutationRollbackConflict : PipeErrorCodes.RegistryMutationRolledBack
                    : null);
        }
    }

    private async Task<PipeResponse> ApplyRecycleBinPinToHomeStateAsync(
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        var item = TryCreateRecycleBinPinToHomeEntry();
        if (item is null)
        {
            return CreateFailure("Recycle Bin 'Pin to Quick access' registry key was not found.");
        }

        RegistryValueMutationTransaction? transaction = null;
        try
        {
            using var menuKey = OpenRegistryKey(RecycleBinPinToHomeRegistryPath, writable: false)
                ?? throw new InvalidOperationException($"Unable to open {RecycleBinPinToHomeRegistryPath}.");
            var existingAppliesTo = menuKey.GetValue("AppliesTo")?.ToString();
            var nextAppliesTo = enable
                ? RemoveRecycleBinParsingNameExclusion(existingAppliesTo)
                : AddRecycleBinParsingNameExclusion(existingAppliesTo);
            transaction = RegistryValueMutationTransaction.Create(
                menuKey,
                RecycleBinPinToHomeRegistryPath,
                new PersistedRegistryValueSnapshot
                {
                    Name = "AppliesTo",
                    Existed = !string.IsNullOrWhiteSpace(nextAppliesTo),
                    Kind = (int)RegistryValueKind.String,
                    StringValue = nextAppliesTo
                });
            menuKey.Dispose();
            ApplyRegistryValueTransaction(transaction);
            var refreshed = TryCreateRecycleBinPinToHomeEntry() ?? item with { IsEnabled = enable };

            var states = await _stateStore.LoadAsync(cancellationToken);
            var state = GetOrCreateState(states, item);
            state.DesiredEnabled = enable;
            state.ObservedEnabled = enable;
            state.IsDeleted = false;
            state.IsPendingApproval = false;
            state.UpdatedAtUtc = DateTimeOffset.UtcNow;
            state.DeletedAtUtc = null;
            state.BackupFilePath = null;
            await _stateStore.SaveAsync(states, cancellationToken);
            VerifiedSwitchCommitted?.Invoke(userContext, [refreshed]);

            NotifyAssociationsChangedBestEffort("RecycleBinPinToHome");
            return new PipeResponse
            {
                Success = true,
                Message = $"{(enable ? "Enabled" : "Disabled")} {refreshed.DisplayName}.",
                Item = refreshed
            };
        }
        catch (Exception ex)
        {
            var rollback = transaction is null
                ? new ShellVerbRollbackResult(false, true, false, null)
                : TryRollbackRegistryValueTransaction(transaction);
            await _logger.LogAsync($"Failed to update Recycle Bin Pin to Quick access: {ex}; RollbackAttempted={rollback.Attempted}; RollbackSucceeded={rollback.Succeeded}; RollbackConflict={rollback.Conflict}.", CancellationToken.None);
            return CreateFailure(
                ex.Message,
                item,
                rollback.Conflict || !rollback.Succeeded
                    ? PipeErrorCodes.RegistryMutationRollbackConflict
                    : transaction?.Applied == true
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : null);
        }
    }

    private static bool ContainsRecycleBinParsingNameExclusion(string? appliesTo)
        => !string.IsNullOrWhiteSpace(appliesTo)
           && appliesTo.Contains(RecycleBinParsingNameExclusion, StringComparison.OrdinalIgnoreCase);

    private static string AddRecycleBinParsingNameExclusion(string? appliesTo)
    {
        if (string.IsNullOrWhiteSpace(appliesTo))
        {
            return RecycleBinParsingNameExclusion;
        }

        if (ContainsRecycleBinParsingNameExclusion(appliesTo))
        {
            return appliesTo.Trim();
        }

        return $"{appliesTo.Trim()} AND {RecycleBinParsingNameExclusion}";
    }

    private static string? RemoveRecycleBinParsingNameExclusion(string? appliesTo)
    {
        if (string.IsNullOrWhiteSpace(appliesTo))
        {
            return appliesTo;
        }

        var updated = Regex.Replace(
            appliesTo,
            $@"\s+AND\s+{Regex.Escape(RecycleBinParsingNameExclusion)}|{Regex.Escape(RecycleBinParsingNameExclusion)}\s+AND\s+|{Regex.Escape(RecycleBinParsingNameExclusion)}",
            string.Empty,
            RegexOptions.IgnoreCase);

        return string.IsNullOrWhiteSpace(updated) ? null : updated.Trim();
    }

    /// <summary>Loads registry-defined children for one verified cascading ShellVerb. This is deliberately on-demand.</summary>
    public Task<PipeResponse> GetShellSubMenuItemsAsync(string parentItemId, CancellationToken cancellationToken, BackendUserContext? userContext)
        => RunPersistentStateOperationAsync(async () =>
        {
            var parent = (await GetSnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(item => string.Equals(item.Id, parentItemId, StringComparison.OrdinalIgnoreCase));
            if (parent is null || !parent.CanManageSubMenuItems)
            {
                return CreateFailure("The cascading menu registration is no longer available.");
            }

            using var parentKey = OpenRegistryKey(parent.BackendRegistryPath, writable: false);
            if (parentKey is null)
            {
                return CreateFailure("The cascading menu registry key no longer exists.", parent);
            }

            var states = await _stateStore.LoadAsync(cancellationToken);
            states.TryGetValue(parent.Id, out var state);
            using var frontendClasses = OpenFrontendClassesForMetadata(userContext);
            var items = EnumerateShellSubMenuItems(parent, parentKey, state, userContext, frontendClasses?.ClassesRoot).ToArray();
            return new PipeResponse { Success = true, Message = "Shell submenu loaded.", ShellSubMenuItems = items };
        }, cancellationToken);

    /// <summary>Applies a child toggle after re-resolving the parent and child from trusted identities.</summary>
    public Task<PipeResponse> SetShellSubMenuItemEnabledAsync(string parentItemId, string childId, bool enable, CancellationToken cancellationToken, BackendUserContext? userContext)
        => RunPersistentStateOperationAsync(async () =>
        {
            var parent = (await GetSnapshotAsync(cancellationToken, userContext))
                .FirstOrDefault(item => string.Equals(item.Id, parentItemId, StringComparison.OrdinalIgnoreCase));
            if (parent is null || !parent.CanManageSubMenuItems)
            {
                return CreateFailure("The cascading menu registration is no longer available.");
            }

            using var parentKey = OpenRegistryKey(parent.BackendRegistryPath, writable: false);
            if (parentKey is null)
            {
                return CreateFailure("The cascading menu registry key no longer exists.", parent);
            }

            var states = await _stateStore.LoadAsync(cancellationToken);
            states.TryGetValue(parent.Id, out var state);
            using var frontendClasses = OpenFrontendClassesForMetadata(userContext);
            var child = EnumerateShellSubMenuItems(parent, parentKey, state, userContext, frontendClasses?.ClassesRoot)
                .FirstOrDefault(item => string.Equals(item.Id, childId, StringComparison.Ordinal));
            if (child is null && MenuDiscoveryCoverage.IsClassicComplete && userContext is not null)
                return new PipeResponse { Success = false, ErrorCode = PipeErrorCodes.MenuItemRemoved,
                    RemovedItemIds = [childId], Message = "The selected submenu item has been removed." };
            if (child is null || child.IsSeparator || !child.CanToggle)
            {
                return CreateFailure("The requested submenu item is not safely manageable.", parent);
            }

            var correlationId = Guid.NewGuid();
            if (child.SourceKind == ShellSubMenuSourceKind.SubCommands)
            {
                var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync("SetShellSubMenuItemEnabled", [parent.BackendRegistryPath], cancellationToken, userContext);
                if (preflight is not null) return preflight;
                var before = parentKey.GetValue("SubCommands")?.ToString() ?? string.Empty;
                var reference = child.ReferenceName!;
                state ??= GetOrCreateState(states, parent);
                var after = UpdateSubCommandsReference(before, reference, enable, state.DisabledSubMenuReferences);
                var transaction = RegistryValueMutationTransaction.Create(
                    parentKey,
                    parent.BackendRegistryPath,
                    new PersistedRegistryValueSnapshot
                    {
                        Name = "SubCommands",
                        Existed = true,
                        Kind = (int)RegistryValueKind.String,
                        StringValue = after
                    });
                try
                {
                    ApplyRegistryValueTransaction(transaction);
                    state.UpdatedAtUtc = DateTimeOffset.UtcNow;
                    await _stateStore.SaveAsync(states, cancellationToken);
                    NotifyAssociationsChangedBestEffort("SetShellSubMenuItemEnabled", correlationId);
                    _logger.LogFireAndForget($"ShellSubMenuMutation: CorrelationId={correlationId}, ParentItemId={parent.Id}, ParentRegistryPath={parent.BackendRegistryPath}, SubMenuSourceKind=SubCommands, ChildId={child.Id}, ReferenceName={reference}, RequestedEnabled={enable}, ObservedEnabledBefore={child.IsEnabled}, ObservedEnabledAfter={enable}, SubCommandsBefore={before}, SubCommandsAfter={after}, Result=Success.");
                }
                catch (Exception ex)
                {
                    var rollback = TryRollbackRegistryValueTransaction(transaction);
                    return CreateFailure(
                        rollback.Succeeded && !rollback.Conflict
                            ? $"{ex.Message} The SubCommands change was rolled back and verified."
                            : $"{ex.Message} The SubCommands rollback could not be completed safely.",
                        parent,
                        rollback.Succeeded && !rollback.Conflict
                            ? PipeErrorCodes.RegistryMutationRolledBack
                            : PipeErrorCodes.RegistryMutationRollbackConflict);
                }
            }
            else
            {
                var target = ResolveSubMenuShellPath(parent, parentKey, child.SourceKind);
                var keyName = child.KeyName;
                var childPath = $@"{target.BackendPath}\{keyName}";
                var preflight = await CreateRegistryWriteProtectionPreflightFailureAsync("SetShellSubMenuItemEnabled", [childPath], cancellationToken, userContext);
                if (preflight is not null) return preflight;
                var childEntry = parent with
                {
                    Id = child.Id,
                    KeyName = keyName,
                    RegistryPath = $@"{target.DisplayPath}\{keyName}",
                    BackendRegistryPath = childPath,
                    SourceRootPath = target.DisplayPath,
                    EntryKind = ContextMenuEntryKind.ShellVerb
                };
                if (!enable && IsProtectedActivationVerb(childEntry, userContext, out _))
                {
                    return CreateFailure(
                        "This active file-type open verb is protected because hiding it could change default activation behavior.",
                        parent,
                        PipeErrorCodes.FileTypeActivationVerbProtected);
                }

                state ??= GetOrCreateState(states, parent);
                var transaction = CreateShellVerbVisibilityTransaction(
                    childEntry,
                    enable,
                    FindShellVerbProvenance(state, childPath));
                try
                {
                    ApplyShellVerbVisibilityTransaction(transaction);
                    state.ShellVerbVisibilityProvenance ??= [];
                    state.ShellVerbVisibilityProvenance.RemoveAll(provenance =>
                        string.Equals(provenance.PhysicalRegistryPath, childPath, StringComparison.OrdinalIgnoreCase));
                    if (!enable && transaction.Provenance is not null)
                    {
                        state.ShellVerbVisibilityProvenance.Add(transaction.Provenance);
                    }
                    state.UpdatedAtUtc = DateTimeOffset.UtcNow;
                    await _stateStore.SaveAsync(states, cancellationToken);
                    NotifyAssociationsChangedBestEffort("SetShellSubMenuItemEnabled", correlationId);
                    _logger.LogFireAndForget($"ShellSubMenuMutation: CorrelationId={correlationId}, ParentItemId={parent.Id}, ParentRegistryPath={parent.BackendRegistryPath}, SubMenuSourceKind={child.SourceKind}, ChildId={child.Id}, ChildRegistryPath={childPath}, RequestedEnabled={enable}, ObservedEnabledBefore={child.IsEnabled}, ObservedEnabledAfter={enable}, Result=Success.");
                }
                catch (Exception ex)
                {
                    var rollback = TryRollbackShellVerbVisibilityTransaction(transaction);
                    var errorCode = rollback.Succeeded && !rollback.Conflict
                        ? PipeErrorCodes.RegistryMutationRolledBack
                        : PipeErrorCodes.RegistryMutationRollbackConflict;
                    await _logger.LogAsync(
                        RuntimeLogLevel.Warning,
                        $"ShellSubMenuMutation: CorrelationId={correlationId}, ParentItemId={parent.Id}, ChildRegistryPath={childPath}, RequestedEnabled={enable}, Result=Failed, RollbackAttempted={rollback.Attempted}, RollbackSucceeded={rollback.Succeeded}, RollbackConflict={rollback.Conflict}, Error={ex}.",
                        CancellationToken.None);
                    return CreateFailure(ex.Message, parent, errorCode);
                }
            }

            return new PipeResponse
            {
                Success = true,
                Message = "Shell submenu item updated.",
                ShellSubMenuItem = child with { IsEnabled = enable }
            };
        }, cancellationToken);

    private IEnumerable<ShellSubMenuItem> EnumerateShellSubMenuItems(ContextMenuEntry parent, RegistryKey parentKey,
        PersistedContextMenuState? state, BackendUserContext? userContext, RegistryKey? frontendClassesRoot)
    {
        var subCommands = parentKey.GetValue("SubCommands")?.ToString();
        if (subCommands is not null && (!string.IsNullOrWhiteSpace(subCommands) || state?.DisabledSubMenuReferences.Count > 0))
        {
            var index = 0;
            foreach (var token in ParseSubCommands(subCommands))
            {
                if (token == "|")
                {
                    yield return new ShellSubMenuItem { Id = $"{parent.Id}|subcommands|separator|{index++}", ParentId = parent.Id, DisplayName = "|", KeyName = "|", IsSeparator = true, SourceKind = ShellSubMenuSourceKind.SubCommands };
                    continue;
                }
                yield return CreateCommandStoreSubMenuItem(parent, token, enabled: true, index++, userContext, frontendClassesRoot);
            }
            foreach (var disabled in state?.DisabledSubMenuReferences ?? [])
                if (!ParseSubCommands(subCommands).Contains(disabled.ReferenceName, StringComparer.OrdinalIgnoreCase))
                    yield return CreateCommandStoreSubMenuItem(parent, disabled.ReferenceName, enabled: false, disabled.OriginalIndex, userContext, frontendClassesRoot);
            yield break;
        }

        var source = !string.IsNullOrWhiteSpace(parentKey.GetValue("ExtendedSubCommandsKey")?.ToString())
            ? ShellSubMenuSourceKind.ExtendedSubCommandsKey : ShellSubMenuSourceKind.ParentShell;
        var shell = ResolveSubMenuShellPath(parent, parentKey, source);
        using var shellKey = OpenRegistryKey(shell.BackendPath, writable: false);
        if (shellKey is null) yield break;
        var index2 = 0;
        foreach (var keyName in shellKey.GetSubKeyNames())
        {
            using var childKey = shellKey.OpenSubKey(keyName, writable: false);
            if (childKey is null) continue;
            var flags = Convert.ToInt32(childKey.GetValue("CommandFlags", 0), CultureInfo.InvariantCulture);
            var separator = flags % 16 >= 8;
            var command = childKey.OpenSubKey("command", writable: false)?.GetValue(null)?.ToString();
            var (icon, iconIndex) = ShellMetadataResolver.ResolveVerbIcon(childKey, command, userContext, frontendClassesRoot);
            yield return new ShellSubMenuItem
            {
                Id = $"{parent.Id}|{source}|{keyName}", ParentId = parent.Id, DisplayName = separator ? "|" : ShellMetadataResolver.ResolveVerbDisplayName(childKey, keyName), KeyName = keyName,
                CommandText = command, IconPath = icon, IconIndex = iconIndex, IsEnabled = !separator && ShellVerbVisibility.IsEnabled(childKey), CanToggle = !separator,
                IsSeparator = separator, IsShared = source == ShellSubMenuSourceKind.ExtendedSubCommandsKey, SourceKind = source
            };
            index2++;
        }
    }

    private static ShellSubMenuItem CreateCommandStoreSubMenuItem(ContextMenuEntry parent, string reference, bool enabled, int index,
        BackendUserContext? userContext, RegistryKey? frontendClassesRoot)
    {
        using var key = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\{reference}", writable: false);
        var command = key?.OpenSubKey("command", writable: false)?.GetValue(null)?.ToString();
        var (icon, iconIndex) = key is null ? (null, 0) : ShellMetadataResolver.ResolveVerbIcon(key, command, userContext, frontendClassesRoot);
        return new ShellSubMenuItem { Id = $"{parent.Id}|subcommands|{reference}|{index}", ParentId = parent.Id, DisplayName = key is null ? reference : ShellMetadataResolver.ResolveVerbDisplayName(key, reference), KeyName = reference, ReferenceName = reference, CommandText = command, IconPath = icon, IconIndex = iconIndex, IsEnabled = enabled, CanToggle = key is not null, IsShared = true, SourceKind = ShellSubMenuSourceKind.SubCommands };
    }

    private static IEnumerable<string> ParseSubCommands(string value) => value.Split(';', StringSplitOptions.TrimEntries).Where(static value => !string.IsNullOrEmpty(value));

    internal static string UpdateSubCommandsReference(string currentValue, string reference, bool enable, List<PersistedShellSubMenuReferenceState> disabled)
    {
        var tokens = ParseSubCommands(currentValue).ToList();
        if (enable)
        {
            var persisted = disabled.FirstOrDefault(x => string.Equals(x.ReferenceName, reference, StringComparison.OrdinalIgnoreCase));
            if (!tokens.Contains(reference, StringComparer.OrdinalIgnoreCase))
            {
                tokens.Insert(Math.Clamp(persisted?.OriginalIndex ?? tokens.Count, 0, tokens.Count), reference);
            }
            disabled.RemoveAll(x => string.Equals(x.ReferenceName, reference, StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            var index = tokens.FindIndex(x => string.Equals(x, reference, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                var persisted = disabled.FirstOrDefault(x => string.Equals(x.ReferenceName, reference, StringComparison.OrdinalIgnoreCase));
                if (persisted is null)
                    disabled.Add(new PersistedShellSubMenuReferenceState { ReferenceName = reference, OriginalIndex = index });
                else
                    persisted.OriginalIndex = index;
                tokens.RemoveAll(x => string.Equals(x, reference, StringComparison.OrdinalIgnoreCase));
            }
        }
        return string.Join(";", tokens);
    }

    private static (string BackendPath, string DisplayPath) ResolveSubMenuShellPath(ContextMenuEntry parent, RegistryKey parentKey, ShellSubMenuSourceKind source)
    {
        if (source == ShellSubMenuSourceKind.ParentShell) return ($@"{parent.BackendRegistryPath}\shell", $@"{parent.RegistryPath}\shell");
        var target = parentKey.GetValue("ExtendedSubCommandsKey")?.ToString()?.Trim().Trim('\\')
            ?? throw new InvalidOperationException("ExtendedSubCommandsKey is missing.");
        if (parent.BackendRegistryPath.StartsWith("HKEY_USERS\\", StringComparison.OrdinalIgnoreCase))
        {
            var sid = parent.BackendRegistryPath.Split('\\')[1];
            var user = $@"HKEY_USERS\{sid}\Software\Classes\{target}\shell";
            if (OpenRegistryKey(user, writable: false) is not null) return (user, $@"{target}\shell");
        }
        return ($@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{target}\shell", $@"{target}\shell");
    }

    private static PersistedShellVerbVisibilityProvenance? FindShellVerbProvenance(
        PersistedContextMenuState state,
        string physicalRegistryPath)
        => state.ShellVerbVisibilityProvenance?.FirstOrDefault(provenance =>
            string.Equals(provenance.PhysicalRegistryPath, physicalRegistryPath, StringComparison.OrdinalIgnoreCase));

    internal static void RefreshShellVerbProvenanceGeneration(
        PersistedContextMenuState state,
        string physicalRegistryPath)
    {
        var provenance = FindShellVerbProvenance(state, physicalRegistryPath);
        if (provenance is null)
        {
            return;
        }

        using var key = OpenRegistryKey(physicalRegistryPath, writable: false)
            ?? throw new InvalidOperationException("The Shell verb disappeared while updating its visibility provenance.");
        provenance.GenerationFingerprint = ShellVerbVisibility.ComputeGenerationFingerprint(key);
    }

    private static ShellVerbVisibilityTransaction CreateShellVerbVisibilityTransaction(
        ContextMenuEntry item,
        bool enable,
        PersistedShellVerbVisibilityProvenance? provenance)
    {
        using var key = OpenRegistryKey(item.BackendRegistryPath, writable: false)
            ?? throw new InvalidOperationException($"Unable to open {item.RegistryPath} for visibility planning.");
        return ShellVerbVisibilityTransaction.Create(key, item.BackendRegistryPath, enable, provenance);
    }

    private void ApplyShellVerbVisibilityTransaction(IShellVerbVisibilityMutation transaction)
    {
        try
        {
            using (var key = OpenRegistryKey(transaction.PhysicalRegistryPath, writable: true)
                   ?? throw new InvalidOperationException($"Unable to open {transaction.PhysicalRegistryPath} for writing."))
            {
                transaction.Apply(key);
            }
        }
        catch (Exception ex) when (IsRegistryAccessDenied(ex)
                                   && ProtectedRegistryMutation.IsEligibleMachineClassesPath(transaction.PhysicalRegistryPath))
        {
            _logger.LogFireAndForget(
                RuntimeLogLevel.Warning,
                $"ProtectedShellVerbFallbackStarted: BackendRegistryPath={transaction.PhysicalRegistryPath}, ContextMenuVisible={transaction.RequestedVisible}, ExecutionContext=[{ScopedRegistryPrivileges.DescribeContext()}], InitialException={ex.GetType().Name}: {ex.Message}");
            ProtectedRegistryMutation.Execute(
                transaction.PhysicalRegistryPath,
                transaction.Apply,
                key =>
                {
                    if (!transaction.Verify(key))
                    {
                        throw new ProtectedRegistryMutationException(
                            PipeErrorCodes.RegistryMutationVerificationFailed,
                            "The requested Shell verb context-menu visibility change could not be verified.");
                    }
                });
            _logger.LogFireAndForget(
                $"ProtectedShellVerbFallbackSucceeded: BackendRegistryPath={transaction.PhysicalRegistryPath}, ContextMenuVisible={transaction.RequestedVisible}, SecurityDescriptorRestored=True.");
        }

        using var verificationKey = OpenRegistryKey(transaction.PhysicalRegistryPath, writable: false)
            ?? throw new ProtectedRegistryMutationException(
                PipeErrorCodes.RegistryMutationVerificationFailed,
                "The Shell verb registry key disappeared after mutation.");
        if (!transaction.Verify(verificationKey))
        {
            throw new ProtectedRegistryMutationException(
                PipeErrorCodes.RegistryMutationVerificationFailed,
                "The requested Shell verb context-menu visibility change could not be verified after reopening the key.");
        }
    }

    private ShellVerbRollbackResult TryRollbackShellVerbVisibilityTransaction(IShellVerbVisibilityMutation transaction)
    {
        if (!transaction.Applied)
        {
            return new ShellVerbRollbackResult(false, true, false, null);
        }

        try
        {
            ShellVerbRollbackResult result;
            try
            {
                using var key = OpenRegistryKey(transaction.PhysicalRegistryPath, writable: true)
                    ?? throw new InvalidOperationException("The physical Shell verb key no longer exists.");
                result = transaction.TryRollback(key);
            }
            catch (Exception ex) when (IsRegistryAccessDenied(ex)
                                       && ProtectedRegistryMutation.IsEligibleMachineClassesPath(transaction.PhysicalRegistryPath))
            {
                result = new ShellVerbRollbackResult(true, false, false, ex.Message);
                ProtectedRegistryMutation.Execute(
                    transaction.PhysicalRegistryPath,
                    key => result = transaction.TryRollback(key),
                    _ => { });
            }

            if (!result.Succeeded || result.Conflict)
            {
                return result;
            }

            using var verificationKey = OpenRegistryKey(transaction.PhysicalRegistryPath, writable: false);
            if (verificationKey is null)
            {
                return new ShellVerbRollbackResult(true, false, false, "The physical key disappeared during rollback verification.");
            }
            return transaction.VerifyRolledBack(verificationKey)
                ? result
                : new ShellVerbRollbackResult(true, false, false, "Fresh rollback read-back did not match the captured value.");
        }
        catch (Exception ex)
        {
            return new ShellVerbRollbackResult(true, false, false, ex.Message);
        }
    }

    private static void ApplyRegistryValueTransaction(RegistryValueMutationTransaction transaction)
    {
        using (var key = transaction.OpenKey(writable: true)
               ?? throw new InvalidOperationException($"Unable to open {transaction.PhysicalRegistryPath} for writing."))
        {
            transaction.Apply(key);
        }
        using var verificationKey = transaction.OpenKey(writable: false)
            ?? throw new InvalidOperationException("The registry key disappeared after mutation.");
        if (!transaction.Verify(verificationKey))
        {
            throw new ProtectedRegistryMutationException(
                PipeErrorCodes.RegistryMutationVerificationFailed,
                "The registry value mutation could not be verified after reopening the key.");
        }
    }

    private static ShellVerbRollbackResult TryRollbackRegistryValueTransaction(RegistryValueMutationTransaction transaction)
    {
        if (!transaction.Applied)
        {
            return new ShellVerbRollbackResult(false, true, false, null);
        }
        try
        {
            ShellVerbRollbackResult result;
            using (var key = transaction.OpenKey(writable: true)
                   ?? throw new InvalidOperationException("The registry key no longer exists."))
            {
                result = transaction.TryRollback(key);
            }
            if (!result.Succeeded || result.Conflict)
            {
                return result;
            }
            using var verification = transaction.OpenKey(writable: false)
                ?? throw new InvalidOperationException("The registry key disappeared during rollback verification.");
            return transaction.VerifyRolledBack(verification)
                ? result
                : new ShellVerbRollbackResult(true, false, false, "Fresh rollback read-back failed.");
        }
        catch (Exception ex)
        {
            return new ShellVerbRollbackResult(true, false, false, ex.Message);
        }
    }

    private void NotifyAssociationsChangedBestEffort(string operation, Guid? transactionId = null)
    {
        try
        {
            ShellChangeNotifier.NotifyAssociationsChanged();
        }
        catch (Exception ex)
        {
            _logger.LogFireAndForget(
                RuntimeLogLevel.Warning,
                $"ShellAssociationNotificationFailed: Operation={operation}, TransactionId={transactionId?.ToString() ?? "<none>"}, Exception={ex}");
        }
    }

    internal static string? ReadParentShellDefaultVerb(string backendRegistryPath)
    {
        var separator = backendRegistryPath.LastIndexOf('\\');
        if (separator <= 0)
        {
            return null;
        }

        using var shellKey = OpenRegistryKey(backendRegistryPath[..separator], writable: false);
        return shellKey?.GetValue(null)?.ToString()?.Trim();
    }

    internal static bool IsProtectedActivationVerb(
        ContextMenuEntry item,
        BackendUserContext? userContext,
        out string reason)
    {
        reason = string.Empty;
        if (item.Category != ContextMenuCategory.File
            || !string.Equals(item.KeyName, "open", StringComparison.OrdinalIgnoreCase)
            || !item.SourceRootPath.EndsWith(@"\shell", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var associationRoot = item.SourceRootPath[..^@"\shell".Length];
        if (associationRoot is "*" or "AllFilesystemObjects"
            || associationRoot.StartsWith("SystemFileAssociations\\", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parentDefault = ReadParentShellDefaultVerb(item.BackendRegistryPath);
        if (string.Equals(parentDefault, item.KeyName, StringComparison.OrdinalIgnoreCase))
        {
            reason = "ParentShellDefaultSelectsTarget";
            return true;
        }

        if (IsEffectiveProgIdForAnyExtension(associationRoot, userContext))
        {
            reason = "EffectiveFileAssociationUsesProgIdOpenVerb";
            return true;
        }

        return false;
    }

    private static bool IsEffectiveProgIdForAnyExtension(string progId, BackendUserContext? userContext)
    {
        using var machineClasses = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes", writable: false);
        using var userClasses = string.IsNullOrWhiteSpace(userContext?.Sid)
            ? null
            : Registry.Users.OpenSubKey($@"{userContext.Sid}\Software\Classes", writable: false);
        using var userFileExts = string.IsNullOrWhiteSpace(userContext?.Sid)
            ? null
            : Registry.Users.OpenSubKey($@"{userContext.Sid}\Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts", writable: false);

        var extensions = (machineClasses?.GetSubKeyNames() ?? [])
            .Concat(userClasses?.GetSubKeyNames() ?? [])
            .Where(static name => name.StartsWith(".", StringComparison.Ordinal))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var extension in extensions)
        {
            using var userChoice = userFileExts?.OpenSubKey($@"{extension}\UserChoice", writable: false);
            var effectiveProgId = userChoice?.GetValue("ProgId")?.ToString();
            if (string.IsNullOrWhiteSpace(effectiveProgId))
            {
                using var userExtension = userClasses?.OpenSubKey(extension, writable: false);
                effectiveProgId = userExtension?.GetValue(null)?.ToString();
            }
            if (string.IsNullOrWhiteSpace(effectiveProgId))
            {
                using var machineExtension = machineClasses?.OpenSubKey(extension, writable: false);
                effectiveProgId = machineExtension?.GetValue(null)?.ToString();
            }
            if (string.Equals(effectiveProgId, progId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    internal static string GetAssociationSourceKind(ContextMenuEntry item)
        => item.IsWindows11ContextMenu
            ? item.Windows11SourceKind == Windows11ContextMenuSourceKind.SystemCommandStore
                ? "Win11SystemCommandStore"
                : "Win11PackagedCom"
            : item.SourceRootPath.StartsWith("SystemFileAssociations\\", StringComparison.OrdinalIgnoreCase)
                ? "SystemFileAssociations"
                : item.EntryKind == ContextMenuEntryKind.ShellExtension
                    ? "ClassicShellExtension"
                    : "ClassicShellVerb";

    private static bool IsRegistryAccessDenied(Exception exception)
        => exception is UnauthorizedAccessException or SecurityException;

    private static string GetShellVerbAttributeValueName(ContextMenuShellAttribute attribute)
        => attribute switch
        {
            ContextMenuShellAttribute.OnlyWithShift => "Extended",
            ContextMenuShellAttribute.OnlyInExplorer => "OnlyInBrowserWindow",
            ContextMenuShellAttribute.NoWorkingDirectory => "NoWorkingDirectory",
            ContextMenuShellAttribute.NeverDefault => "NeverDefault",
            ContextMenuShellAttribute.ShowAsDisabledIfHidden => "ShowAsDisabledIfHidden",
            _ => throw new InvalidOperationException($"Unsupported shell attribute: {attribute}")
        };

    private async Task<ShellExtensionMutationTransaction> CreateShellExtensionMutationTransactionAsync(
        ContextMenuEntry item,
        bool enable,
        CancellationToken cancellationToken,
        BackendUserContext? userContext)
    {
        if (item.IsWindows11ContextMenu)
        {
            throw new InvalidOperationException("Windows 11 context menu entries must use the Windows 11 blocked-list path.");
        }

        if (!item.CanToggle || !SupportsClassicShellExtensionContainerToggle(item.BackendRegistryPath))
        {
            throw new InvalidOperationException(
                $"'{item.RegistryPath}' is not a classic ContextMenuHandlers registration and has no verified per-registration toggle operation.");
        }

        // Re-resolve both active and disabled mirror containers from the stable
        // Id. Scene roots (for example SystemFileAssociations) intentionally do
        // not belong to MonitoredRoots, so enumerating only the global catalog
        // would silently reduce this to an unverified frontend fallback path.
        var physicalCandidates = await FindEntriesByIdAsync(item.Id, cancellationToken, userContext);
        if (physicalCandidates.Count == 0)
        {
            throw new InvalidOperationException(
                $"The physical Shell Extension registration for '{item.Id}' could not be re-resolved.");
        }

        var physicalEntries = ResolvePhysicalShellExtensionEntries(item, physicalCandidates);

        if (!string.IsNullOrWhiteSpace(item.HandlerClsid)
            && physicalEntries.Any(entry => !string.Equals(
                entry.HandlerClsid,
                item.HandlerClsid,
                StringComparison.OrdinalIgnoreCase)))
        {
            throw new InvalidOperationException(
                $"The physical Shell Extension registration for '{item.Id}' no longer matches handler '{item.HandlerClsid}'.");
        }

        await Task.CompletedTask;
        return ShellExtensionMutationTransaction.Create(physicalEntries, enable);
    }

    /// <summary>
    /// Resolves every physical registration that must be toggled for a logical
    /// classic Shell Extension item. A single logical Id can be backed by
    /// several physical registrations (machine-level HKLM and per-user
    /// HKEY_USERS copies, plus the active and disabled mirror containers), and
    /// all of them must move together or the item would still appear enabled
    /// after the mutation. When no candidate matches (scene / fallback items
    /// that are not re-enumerable through the standard monitored roots), the
    /// caller's entry is returned unchanged to preserve single-registration
    /// behavior.
    /// </summary>
    internal static IReadOnlyList<ContextMenuEntry> ResolvePhysicalShellExtensionEntries(
        ContextMenuEntry item,
        IEnumerable<ContextMenuEntry> physicalCandidates)
    {
        var matches = physicalCandidates
            .Where(entry => entry.EntryKind == ContextMenuEntryKind.ShellExtension
                            && string.Equals(entry.Id, item.Id, StringComparison.OrdinalIgnoreCase))
            .ToArray();

        return matches.Length == 0 ? [item] : matches;
    }

    internal sealed class ShellExtensionMutationTransaction
    {
        private readonly List<ShellExtensionMoveJournal> _moves;

        private ShellExtensionMutationTransaction(List<ShellExtensionMoveJournal> moves)
        {
            _moves = moves;
        }

        public int AppliedCount => _moves.Count(static move => move.Applied);

        public static ShellExtensionMutationTransaction Create(
            IEnumerable<ContextMenuEntry> physicalEntries,
            bool enable)
        {
            var moves = new List<ShellExtensionMoveJournal>();
            foreach (var physical in physicalEntries
                         .DistinctBy(static entry => entry.BackendRegistryPath, StringComparer.OrdinalIgnoreCase))
            {
                var sourcePath = physical.BackendRegistryPath;
                var sourceIsDisabled = IsDisabledContextMenuHandlersPath(sourcePath);
                if (enable == !sourceIsDisabled)
                {
                    continue;
                }

                var destinationPath = GetSiblingContextMenuHandlersPath(sourcePath, enable);
                using var source = OpenRegistryKey(sourcePath, writable: false)
                    ?? throw new InvalidOperationException($"Source Shell Extension registration was not found: {sourcePath}.");
                using var destination = OpenRegistryKey(destinationPath, writable: false);
                if (destination is not null && !RegistryKeyTreesEquivalent(source, destination))
                {
                    throw new InvalidOperationException(
                        $"Cannot move Shell Extension registration because the destination conflicts with the source. Source={sourcePath}; Destination={destinationPath}.");
                }

                moves.Add(new ShellExtensionMoveJournal(
                    sourcePath,
                    destinationPath,
                    destination is not null,
                    ComputeRegistryKeyTreeFingerprint(source)));
            }

            return new ShellExtensionMutationTransaction(moves);
        }

        public void Apply(Action<int>? beforeMove = null)
        {
            for (var index = 0; index < _moves.Count; index++)
            {
                beforeMove?.Invoke(index);
                var move = _moves[index];
                MoveRegistryKeySafely(move.SourcePath, move.DestinationPath);
                move.Applied = true;
            }
        }

        public ShellVerbRollbackResult TryRollback()
        {
            if (AppliedCount == 0)
            {
                return new ShellVerbRollbackResult(false, true, false, null);
            }

            var errors = new List<string>();
            var conflict = false;
            foreach (var move in _moves.Where(static move => move.Applied).Reverse())
            {
                try
                {
                    using (var destination = OpenRegistryKey(move.DestinationPath, writable: false))
                    {
                        if (destination is null)
                        {
                            errors.Add($"Destination disappeared: {move.DestinationPath}");
                            continue;
                        }
                        if (!string.Equals(
                                ComputeRegistryKeyTreeFingerprint(destination),
                                move.SourceFingerprint,
                                StringComparison.Ordinal))
                        {
                            conflict = true;
                            errors.Add($"Destination was externally modified: {move.DestinationPath}");
                            continue;
                        }
                    }

                    using (var currentSource = OpenRegistryKey(move.SourcePath, writable: false))
                    {
                        if (currentSource is not null)
                        {
                            conflict = true;
                            errors.Add($"Source was externally recreated: {move.SourcePath}");
                            continue;
                        }
                    }

                    if (move.DestinationExistedBefore)
                    {
                        using var destination = OpenRegistryKey(move.DestinationPath, writable: false)!;
                        using var restoredSource = CreateRegistrySubKey(move.SourcePath, writable: true)
                            ?? throw new InvalidOperationException($"Unable to recreate {move.SourcePath}.");
                        CopyRegistryKeyTree(destination, restoredSource);
                        VerifyRegistryKeyTree(destination, restoredSource);
                    }
                    else
                    {
                        MoveRegistryKeySafely(move.DestinationPath, move.SourcePath);
                    }

                    using var verification = OpenRegistryKey(move.SourcePath, writable: false);
                    if (verification is null
                        || !string.Equals(
                            ComputeRegistryKeyTreeFingerprint(verification),
                            move.SourceFingerprint,
                            StringComparison.Ordinal))
                    {
                        errors.Add($"Restored source verification failed: {move.SourcePath}");
                        continue;
                    }

                    move.Applied = false;
                }
                catch (Exception ex)
                {
                    errors.Add($"{move.SourcePath}: {ex.Message}");
                }
            }

            return new ShellVerbRollbackResult(
                Attempted: true,
                Succeeded: errors.Count == 0,
                Conflict: conflict,
                Error: errors.Count == 0 ? null : string.Join(" | ", errors));
        }

        private sealed class ShellExtensionMoveJournal(
            string sourcePath,
            string destinationPath,
            bool destinationExistedBefore,
            string sourceFingerprint)
        {
            public string SourcePath { get; } = sourcePath;
            public string DestinationPath { get; } = destinationPath;
            public bool DestinationExistedBefore { get; } = destinationExistedBefore;
            public string SourceFingerprint { get; } = sourceFingerprint;
            public bool Applied { get; set; }
        }
    }

    internal static string GetSiblingContextMenuHandlersPath(string sourcePath, bool enable)
    {
        var sourceIsDisabled = IsDisabledContextMenuHandlersPath(sourcePath);
        if (enable)
        {
            if (!sourceIsDisabled)
            {
                return sourcePath;
            }

            return sourcePath.Replace(@"\shellex\-ContextMenuHandlers\", @"\shellex\ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase);
        }

        if (sourceIsDisabled)
        {
            return sourcePath;
        }

        if (!sourcePath.Contains(@"\shellex\ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"'{sourcePath}' is not a classic ContextMenuHandlers registration path.");
        }

        return sourcePath.Replace(@"\shellex\ContextMenuHandlers\", @"\shellex\-ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsDisabledContextMenuHandlersPath(string path)
        => path.Contains(@"\shellex\-ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase);

    internal static bool SupportsClassicShellExtensionContainerToggle(string path)
        => path.Contains(@"\shellex\ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase)
           || IsDisabledContextMenuHandlersPath(path);

    internal static void MoveRegistryKeySafely(string sourcePath, string destinationPath)
    {
        if (string.Equals(sourcePath, destinationPath, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        using var existingDestination = OpenRegistryKey(destinationPath, writable: false);
        if (existingDestination is not null)
        {
            // The destination already exists. Two situations are possible:
            // 1. A duplicate/recreated copy of an already-disabled registration
            //    whose registry tree is equivalent to the source. This happens
            //    when a third-party application recreates the active copy while
            //    ContextMenuMgr keeps the disabled copy. The requested state can
            //    be reconciled by removing only the redundant source.
            // 2. A genuinely conflicting registration (different CLSID or
            //    different registry tree). Both registrations must be preserved
            //    and the operation must fail safely.
            using var source = OpenRegistryKey(sourcePath, writable: false)
                ?? throw new InvalidOperationException($"Source shell-extension registration was not found: {sourcePath}.");

            if (RegistryKeyTreesEquivalent(source, existingDestination))
            {
                var destinationDefaultValue = existingDestination.GetValue(null)?.ToString();

                // Remove only the redundant source. The existing destination is
                // never deleted or overwritten by this path.
                DeleteRegistryKeyTree(sourcePath);
                using var sourceVerification = OpenRegistryKey(sourcePath, writable: false);
                if (sourceVerification is not null)
                {
                    throw new InvalidOperationException(
                        $"The redundant source shell-extension registration still exists after reconciliation: {sourcePath}.");
                }

                using var destinationVerification = OpenRegistryKey(destinationPath, writable: false);
                if (destinationVerification is null
                    || !string.Equals(
                        destinationVerification.GetValue(null)?.ToString(),
                        destinationDefaultValue,
                        StringComparison.Ordinal))
                {
                    throw new InvalidOperationException(
                        $"The existing destination shell-extension registration was lost or changed during reconciliation: {destinationPath}.");
                }

                return;
            }

            throw new InvalidOperationException(
                $"Cannot move shell-extension registration because the destination already exists and is not equivalent to the source. Source={sourcePath}; Destination={destinationPath}. Resolve the active/disabled registration conflict explicitly.");
        }

        RegistryKey? destination = null;
        try
        {
            using (var source = OpenRegistryKey(sourcePath, writable: false)
                   ?? throw new InvalidOperationException($"Source shell-extension registration was not found: {sourcePath}."))
            {
                destination = CreateRegistrySubKey(destinationPath, writable: true)
                    ?? throw new InvalidOperationException($"Unable to create destination shell-extension registration: {destinationPath}.");
                CopyRegistryKeyTree(source, destination);
                VerifyRegistryKeyTree(source, destination);
                destination.Dispose();
                destination = null;
            }

            DeleteRegistryKeyTree(sourcePath);
            using var sourceVerification = OpenRegistryKey(sourcePath, writable: false);
            if (sourceVerification is not null)
            {
                throw new InvalidOperationException($"The source shell-extension registration still exists after move: {sourcePath}.");
            }
        }
        catch
        {
            destination?.Dispose();
            // Only remove a destination which was created during this failed move.
            // An already-existing destination is rejected before this point.
            using var sourceStillExists = OpenRegistryKey(sourcePath, writable: false);
            if (sourceStillExists is not null)
            {
                DeleteRegistryKeyTree(destinationPath);
            }

            throw;
        }
    }

    private static void CopyRegistryKeyTree(RegistryKey source, RegistryKey destination)
    {
        foreach (var valueName in source.GetValueNames())
        {
            // Registry values cannot retain a null payload; use the Windows-compatible
            // empty string representation if a provider exposes one as null.
            destination.SetValue(valueName, source.GetValue(valueName) ?? string.Empty, source.GetValueKind(valueName));
        }

        foreach (var subKeyName in source.GetSubKeyNames())
        {
            using var sourceChild = source.OpenSubKey(subKeyName, writable: false)
                ?? throw new InvalidOperationException($"Unable to read source subkey '{subKeyName}'.");
            using var destinationChild = destination.CreateSubKey(subKeyName, writable: true)
                ?? throw new InvalidOperationException($"Unable to create destination subkey '{subKeyName}'.");
            CopyRegistryKeyTree(sourceChild, destinationChild);
        }
    }

    private static void VerifyRegistryKeyTree(RegistryKey source, RegistryKey destination)
    {
        var sourceValues = source.GetValueNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        var destinationValues = destination.GetValueNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!sourceValues.SequenceEqual(destinationValues, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The destination shell-extension registration values do not match the source.");
        }

        foreach (var valueName in sourceValues)
        {
            if (source.GetValueKind(valueName) != destination.GetValueKind(valueName)
                || !RegistryValueEquals(source.GetValue(valueName), destination.GetValue(valueName)))
            {
                throw new InvalidOperationException($"The destination value '{valueName}' does not match the source registration.");
            }
        }

        var sourceSubKeys = source.GetSubKeyNames().OrderBy(static key => key, StringComparer.OrdinalIgnoreCase).ToArray();
        var destinationSubKeys = destination.GetSubKeyNames().OrderBy(static key => key, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!sourceSubKeys.SequenceEqual(destinationSubKeys, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("The destination shell-extension registration subkeys do not match the source.");
        }

        foreach (var subKeyName in sourceSubKeys)
        {
            using var sourceChild = source.OpenSubKey(subKeyName, writable: false)
                ?? throw new InvalidOperationException($"Unable to re-open source subkey '{subKeyName}'.");
            using var destinationChild = destination.OpenSubKey(subKeyName, writable: false)
                ?? throw new InvalidOperationException($"Unable to re-open destination subkey '{subKeyName}'.");
            VerifyRegistryKeyTree(sourceChild, destinationChild);
        }
    }

    /// <summary>
    /// Determines whether two registry key trees represent the same registration.
    /// The comparison is conservative: every value (including the default value
    /// which carries the Handler CLSID), its <see cref="RegistryValueKind"/>, its
    /// payload (strings, binary and multi-string values), and every nested subkey
    /// must match. Any difference makes the registrations non-equivalent so the
    /// caller can treat the situation as a conflict instead of destroying data.
    /// Security descriptors are intentionally not compared: the disabled mirror
    /// may legitimately inherit different container ACLs than the recreated copy.
    /// </summary>
    private static bool RegistryKeyTreesEquivalent(RegistryKey left, RegistryKey right)
    {
        var leftValues = left.GetValueNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        var rightValues = right.GetValueNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!leftValues.SequenceEqual(rightValues, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var valueName in leftValues)
        {
            if (left.GetValueKind(valueName) != right.GetValueKind(valueName)
                || !RegistryValueEquals(left.GetValue(valueName), right.GetValue(valueName)))
            {
                return false;
            }
        }

        var leftSubKeys = left.GetSubKeyNames().OrderBy(static key => key, StringComparer.OrdinalIgnoreCase).ToArray();
        var rightSubKeys = right.GetSubKeyNames().OrderBy(static key => key, StringComparer.OrdinalIgnoreCase).ToArray();
        if (!leftSubKeys.SequenceEqual(rightSubKeys, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        foreach (var subKeyName in leftSubKeys)
        {
            using var leftChild = left.OpenSubKey(subKeyName, writable: false);
            using var rightChild = right.OpenSubKey(subKeyName, writable: false);
            if (leftChild is null || rightChild is null || !RegistryKeyTreesEquivalent(leftChild, rightChild))
            {
                return false;
            }
        }

        return true;
    }

    private static string ComputeRegistryKeyTreeFingerprint(RegistryKey key)
    {
        var material = new StringBuilder();
        AppendRegistryKeyTreeFingerprint(key, material);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(material.ToString())));
    }

    private static void AppendRegistryKeyTreeFingerprint(RegistryKey key, StringBuilder material)
    {
        foreach (var valueName in key.GetValueNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase))
        {
            var value = key.GetValue(valueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            material.Append("V:").Append(valueName).Append(':').Append((int)key.GetValueKind(valueName)).Append(':');
            switch (value)
            {
                case byte[] bytes:
                    material.Append(Convert.ToBase64String(bytes));
                    break;
                case string[] strings:
                    material.AppendJoin('\u001f', strings);
                    break;
                default:
                    material.Append(Convert.ToString(value, CultureInfo.InvariantCulture));
                    break;
            }
            material.Append('\u001e');
        }

        foreach (var subKeyName in key.GetSubKeyNames().OrderBy(static value => value, StringComparer.OrdinalIgnoreCase))
        {
            material.Append("K:").Append(subKeyName).Append('\u001e');
            using var child = key.OpenSubKey(subKeyName, writable: false)
                ?? throw new InvalidOperationException($"Unable to read registry subkey '{subKeyName}' while fingerprinting.");
            AppendRegistryKeyTreeFingerprint(child, material);
        }
    }

    private static bool RegistryValueEquals(object? left, object? right)
    {
        if (left is string[] leftArray && right is string[] rightArray)
        {
            return leftArray.SequenceEqual(rightArray, StringComparer.Ordinal);
        }

        if (left is byte[] leftBytes && right is byte[] rightBytes)
        {
            return leftBytes.SequenceEqual(rightBytes);
        }

        return Equals(left, right);
    }

    private static EnhanceAttributeWriteResult? SetEnhanceShellItemEnabled(
        string relativeGroupPath,
        XElement itemElement,
        bool enable,
        string cultureName,
        BackendUserContext userContext,
        FileLogger? logger)
    {
        var keyName = itemElement.Attribute("KeyName")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(keyName))
        {
            throw new InvalidOperationException("Enhance shell items require a KeyName attribute.");
        }

        var registryPath = $@"{relativeGroupPath}\shell\{keyName}";
        if (enable)
        {
            return WriteEnhanceSubKeysValue(itemElement, registryPath, cultureName, userContext, logger);
        }
        else
        {
            DeleteUserClassesSubKeyTree(userContext, registryPath);

            // Best-effort legacy machine-wide cleanup for built-in enhance items.
            try
            {
                DeleteRegistrySubKeyTreeWithFallback(registryPath);
            }
            catch (UnauthorizedAccessException)
            {
                // Log a warning but do not fail the user-level operation.
                _ = registryPath; // Suppress unused warning; path is logged by caller.
            }

            return null;
        }
    }

    private static void SetEnhanceShellExItemEnabled(
        string relativeGroupPath,
        XElement itemElement,
        bool enable,
        BackendUserContext userContext)
    {
        var guidText = itemElement.Element("Guid")?.Value?.Trim();
        if (!Guid.TryParse(guidText, out var guid))
        {
            throw new InvalidOperationException("Enhance shell extension items require a valid Guid element.");
        }

        var keyName = itemElement.Element("KeyName")?.Value?.Trim();
        if (string.IsNullOrWhiteSpace(keyName))
        {
            keyName = guid.ToString("B");
        }

        var handlersRelativePath = $@"{relativeGroupPath}\shellex\ContextMenuHandlers";
        if (enable)
        {
            EnableBackupPrivilege();

            using var handlersKey = CreateUserClassesSubKey(userContext, handlersRelativePath);

            foreach (var subKeyName in handlersKey.GetSubKeyNames())
            {
                using var subKey = handlersKey.OpenSubKey(subKeyName, writable: false);
                var value = subKey?.GetValue(null)?.ToString();
                if (Guid.TryParse(value, out var actualGuid) && actualGuid == guid)
                {
                    return;
                }
            }

            var targetRelativePath = $@"{handlersRelativePath}\{keyName}";
            using var targetKey = OpenUserClassesSubKey(userContext, targetRelativePath, writable: false);
            var targetValue = targetKey?.GetValue(null)?.ToString();
            if (targetKey is not null
                && (!Guid.TryParse(targetValue, out var existingGuid) || existingGuid != guid))
            {
                targetRelativePath = GetUniqueUserClassesPath(userContext, handlersRelativePath, keyName);
            }

            using var targetKeyWritable = CreateUserClassesSubKey(userContext, targetRelativePath);
            targetKeyWritable.SetValue(string.Empty, guid.ToString("B"), RegistryValueKind.String);
        }
        else
        {
            EnableBackupPrivilege();

            using var handlersKey = OpenUserClassesSubKey(userContext, handlersRelativePath, writable: true);
            if (handlersKey is null)
            {
                return;
            }

            foreach (var subKeyName in handlersKey.GetSubKeyNames())
            {
                using var subKey = handlersKey.OpenSubKey(subKeyName, writable: false);
                var value = subKey?.GetValue(null)?.ToString();
                if (Guid.TryParse(value, out var actualGuid) && actualGuid == guid)
                {
                    try
                    {
                        handlersKey.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        DeleteUserClassesSubKeyTree(userContext, $@"{handlersRelativePath}\{subKeyName}");
                    }
                }
            }

            // Best-effort legacy machine-wide cleanup.
            try
            {
                using var machineHandlersKey = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Classes\{handlersRelativePath}", writable: true);
                if (machineHandlersKey is not null)
                {
                    foreach (var subKeyName in machineHandlersKey.GetSubKeyNames())
                    {
                        using var subKey = machineHandlersKey.OpenSubKey(subKeyName, writable: false);
                        var value = subKey?.GetValue(null)?.ToString();
                        if (Guid.TryParse(value, out var actualGuid) && actualGuid == guid)
                        {
                            try
                            {
                                machineHandlersKey.DeleteSubKeyTree(subKeyName, throwOnMissingSubKey: false);
                            }
                            catch (UnauthorizedAccessException)
                            {
                                DeleteRegistrySubKeyTreeWithFallback($@"{handlersRelativePath}\{subKeyName}");
                            }
                        }
                    }
                }
            }
            catch (UnauthorizedAccessException)
            {
                // Legacy machine cleanup is best-effort; do not fail the user-level operation.
            }
        }
    }

    private static string GetUniqueUserClassesPath(BackendUserContext userContext, string parentRelativePath, string baseKeyName)
    {
        var candidate = baseKeyName;
        var index = 1;
        while (OpenUserClassesSubKey(userContext, $@"{parentRelativePath}\{candidate}", writable: false) is not null)
        {
            candidate = $"{baseKeyName} ({index})";
            index++;
        }

        return $@"{parentRelativePath}\{candidate}";
    }

    private static EnhanceAttributeWriteResult? WriteEnhanceSubKeysValue(
        XElement keyElement,
        string registryPath,
        string cultureName,
        BackendUserContext userContext,
        FileLogger? logger)
    {
        if (!ShouldIncludeNode(keyElement, cultureName))
        {
            return null;
        }

        EnableBackupPrivilege();
        EnhanceAttributeWriteResult? result = null;

        var defaultValue = keyElement.Attribute("Default")?.Value;
        if (!string.IsNullOrWhiteSpace(defaultValue))
        {
            if (string.Equals(keyElement.Name.LocalName, "Command", StringComparison.OrdinalIgnoreCase))
            {
                defaultValue = CanonicalizeEnhanceCommandDefaultValue(defaultValue);
            }
            else
            {
                defaultValue = EnhanceMenuTextSanitizer.StripMenuAcceleratorAmpersands(defaultValue);
            }

            using var userClasses = GetUserClassesRoot(userContext, writable: true);
            using var key = userClasses.CreateSubKey(registryPath, writable: true);
            var expandedDefaultValue = string.Equals(keyElement.Name.LocalName, "Command", StringComparison.OrdinalIgnoreCase)
                ? ExpandEnhanceCommandEnvironmentVariables(defaultValue)
                : Environment.ExpandEnvironmentVariables(defaultValue);
            key?.SetValue(string.Empty, expandedDefaultValue, RegistryValueKind.String);
        }
        else if (string.Equals(keyElement.Name.LocalName, "Command", StringComparison.OrdinalIgnoreCase))
        {
            WriteEnhanceCommandValue(keyElement, registryPath, cultureName, userContext, logger);
        }

        result = WriteEnhanceAttributesValue(keyElement.Element("Value"), registryPath, cultureName, userContext);

        var subKeyElement = keyElement.Element("SubKey");
        if (subKeyElement is null)
        {
            return result;
        }

        foreach (var childElement in subKeyElement.Elements())
        {
            var childResult = WriteEnhanceSubKeysValue(childElement, $@"{registryPath}\{childElement.Name.LocalName}", cultureName, userContext, logger);
            result ??= childResult;
        }

        return result;
    }

    private static EnhanceAttributeWriteResult? WriteEnhanceAttributesValue(XElement? valueElement, string registryPath, string cultureName, BackendUserContext userContext)
    {
        if (valueElement is null || !ShouldIncludeNode(valueElement, cultureName))
        {
            return null;
        }

        EnableBackupPrivilege();

        using var userClasses = GetUserClassesRoot(userContext, writable: true);
        using var key = userClasses.CreateSubKey(registryPath, writable: true);
        if (key is null)
        {
            throw new InvalidOperationException(
                $"Unable to create per-user registry key: HKEY_USERS\\{userContext.Sid}\\{UserClassesPath}\\{registryPath}.");
        }

        string? selectedMuiVerb = null;
        var cultureOverrideApplied = false;
        foreach (var valueNode in SelectLocalizedElementsForWrite(valueElement.Elements(), cultureName))
        {
            var nodeHasExactCulture = HasExactNormalizedCulture(valueNode, cultureName);
            foreach (var attribute in valueNode.Attributes())
            {
                if (string.IsNullOrWhiteSpace(attribute.Name.LocalName)
                    || string.Equals(attribute.Name.LocalName, "Default", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                var attributeValue = attribute.Value;
                switch (valueNode.Name.LocalName)
                {
                    case "REG_SZ":
                        if (string.Equals(attribute.Name.LocalName, "MUIVerb", StringComparison.OrdinalIgnoreCase))
                        {
                            attributeValue = EnhanceMenuTextSanitizer.StripMenuAcceleratorAmpersands(attributeValue);
                            selectedMuiVerb = Environment.ExpandEnvironmentVariables(attributeValue);
                            cultureOverrideApplied = nodeHasExactCulture;
                        }

                        key.SetValue(attribute.Name.LocalName, Environment.ExpandEnvironmentVariables(attributeValue), RegistryValueKind.String);
                        break;
                    case "REG_EXPAND_SZ":
                        key.SetValue(attribute.Name.LocalName, attributeValue, RegistryValueKind.ExpandString);
                        break;
                    case "REG_BINARY":
                        key.SetValue(attribute.Name.LocalName, ConvertToBinary(attributeValue), RegistryValueKind.Binary);
                        break;
                    case "REG_DWORD":
                        var numericBase = attributeValue.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? 16 : 10;
                        var numericValue = numericBase == 16 ? attributeValue[2..] : attributeValue;
                        key.SetValue(attribute.Name.LocalName, Convert.ToInt32(numericValue, numericBase), RegistryValueKind.DWord);
                        break;
                }
            }
        }

        return selectedMuiVerb is null
            ? null
            : new EnhanceAttributeWriteResult(selectedMuiVerb, cultureOverrideApplied);
    }

    private static void WriteEnhanceCommandValue(
        XElement commandElement,
        string registryPath,
        string cultureName,
        BackendUserContext userContext,
        FileLogger? logger)
    {
        var compilation = CompileEnhanceCommandValue(commandElement, cultureName);

        logger?.LogFireAndForget(
            "EnhanceCommandCompile: "
            + $"KeyName={GetEnhanceCommandKeyName(commandElement)}, "
            + $"RegistryPath={registryPath}, "
            + $"FileName={compilation.FileName}, "
            + $"Verb={compilation.ShellExecuteVerb}, "
            + $"GeneratedCommandKind={compilation.GeneratedCommandKind}, "
            + $"GeneratedFileCreated={compilation.GeneratedFileCreated}, "
            + $"WrapperReason={compilation.WrapperReason}, "
            + $"FinalCommand={compilation.Command}.");

        EnableBackupPrivilege();

        using var userClasses = GetUserClassesRoot(userContext, writable: true);
        using var key = userClasses.CreateSubKey(registryPath, writable: true);
        key?.SetValue(string.Empty, compilation.Command, RegistryValueKind.String);
    }

    private sealed record EnhanceAttributeWriteResult(string MuiVerb, bool CultureOverrideApplied);

    private static byte[] ConvertToBinary(string value)
    {
        var compact = Regex.Replace(value, @"\s+", string.Empty);
        if (compact.Length == 0)
        {
            return [];
        }

        if (compact.Length % 2 != 0 || !Regex.IsMatch(compact, @"\A[0-9a-fA-F]+\z"))
        {
            throw new FormatException($"REG_BINARY value '{value}' is not valid hexadecimal byte data.");
        }

        var bytes = new byte[compact.Length / 2];
        for (var index = 0; index < bytes.Length; index++)
        {
            bytes[index] = Convert.ToByte(compact.Substring(index * 2, 2), 16);
        }

        return bytes;
    }

    private static string? ResolveEditableText(RegistryKey itemKey, string? defaultValue)
    {
        var muiVerb = itemKey.GetValue("MUIVerb")?.ToString();
        if (!string.IsNullOrWhiteSpace(muiVerb))
        {
            return ShellMetadataResolver.ResolveResourceString(muiVerb);
        }

        if (!HasMultiItemSubCommands(itemKey) && !string.IsNullOrWhiteSpace(defaultValue))
        {
            return ShellMetadataResolver.ResolveResourceString(defaultValue);
        }

        return null;
    }

    private static bool HasMultiItemSubCommands(RegistryKey itemKey)
    {
        var subCommands = itemKey.GetValue("SubCommands")?.ToString();
        if (!string.IsNullOrWhiteSpace(subCommands))
        {
            return true;
        }

        var extendedSubCommandsKey = itemKey.GetValue("ExtendedSubCommandsKey")?.ToString();
        return !string.IsNullOrWhiteSpace(extendedSubCommandsKey);
    }

    internal static bool HasManageableSubMenuItems(RegistryKey itemKey, string parentBackendPath)
    {
        var subCommands = itemKey.GetValue("SubCommands")?.ToString();
        if (!string.IsNullOrWhiteSpace(subCommands))
        {
            foreach (var name in ParseSubCommands(subCommands).Where(static name => name != "|"))
            {
                using var command = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CommandStore\shell\{name}", writable: false);
                if (command is not null) return true;
            }
            return false;
        }

        var extended = itemKey.GetValue("ExtendedSubCommandsKey")?.ToString()?.Trim().Trim('\\');
        if (!string.IsNullOrWhiteSpace(extended))
        {
            if (parentBackendPath.StartsWith("HKEY_USERS\\", StringComparison.OrdinalIgnoreCase))
            {
                var sid = parentBackendPath.Split('\\')[1];
                using var userShell = OpenRegistryKey($@"HKEY_USERS\{sid}\Software\Classes\{extended}\shell", writable: false);
                if (userShell?.SubKeyCount > 0) return true;
            }
            using var machineShell = OpenRegistryKey($@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\{extended}\shell", writable: false);
            return machineShell?.SubKeyCount > 0;
        }

        using var shellKey = itemKey.OpenSubKey("shell", writable: false);
        return shellKey?.SubKeyCount > 0;
    }

    private static bool CanEditCommandText(RegistryKey itemKey, RegistryKey? commandKey)
    {
        if (HasMultiItemSubCommands(itemKey))
        {
            return false;
        }

        if (commandKey?.GetValue("DelegateExecute") is not null)
        {
            return false;
        }

        using var dropTargetKey = itemKey.OpenSubKey("DropTarget", writable: false);
        if (dropTargetKey?.GetValue("CLSID") is not null)
        {
            return false;
        }

        return itemKey.GetValue("ExplorerCommandHandler") is null;
    }

    private bool CanEditDisplayText(ContextMenuEntry item, BackendUserContext? userContext)
    {
        if (item.EntryKind != ContextMenuEntryKind.ShellVerb)
        {
            return false;
        }

        return !HasMultiItemSubCommands(item.RegistryPath, userContext)
               && !string.Equals(item.KeyName, "open", StringComparison.OrdinalIgnoreCase);
    }

    private bool HasMultiItemSubCommands(string registryPath, BackendUserContext? userContext)
    {
        using var frontendClasses = OpenFrontendClassesForMetadata(userContext);
        var classesRoot = frontendClasses?.ClassesRoot ?? Registry.ClassesRoot;
        using var itemKey = classesRoot.OpenSubKey(registryPath, writable: false);
        return itemKey is not null && HasMultiItemSubCommands(itemKey);
    }

    private static PipeResponse CreateFailure(string message, ContextMenuEntry? item = null, string? errorCode = null)
    {
        return new PipeResponse
        {
            Success = false,
            Message = message,
            Item = item,
            ErrorCode = errorCode
        };
    }

    private static RegistryKey OpenUserRegistryRoot(BackendUserContext userContext, bool writable)
    {
        if (string.IsNullOrWhiteSpace(userContext.Sid))
        {
            throw new InvalidOperationException("The frontend user SID is not available.");
        }

        return Registry.Users.OpenSubKey(userContext.Sid, writable)
            ?? throw new InvalidOperationException($"The registry hive for user {userContext.Sid} is not loaded.");
    }

    private static IEnumerable<RegistryRootDescriptor> GetSceneRoots(ContextMenuSceneKind sceneKind, string? scopeValue, BackendUserContext? userContext)
    {
        return sceneKind switch
        {
            ContextMenuSceneKind.LnkFile => CreateShellSceneRoots(ContextMenuCategory.File, "lnkfile"),
            ContextMenuSceneKind.UwpShortcut => CreateShellSceneRoots(ContextMenuCategory.File, "Launcher.ImmersiveApplication"),
            ContextMenuSceneKind.ExeFile => CreateShellSceneRoots(ContextMenuCategory.File, "exefile"),
            ContextMenuSceneKind.UnknownType => CreateShellSceneRoots(ContextMenuCategory.File, "Unknown"),
            ContextMenuSceneKind.CustomExtension => CreateCustomExtensionRoots(scopeValue, userContext),
            ContextMenuSceneKind.PerceivedType => CreatePerceivedTypeRoots(scopeValue),
            ContextMenuSceneKind.DirectoryType => CreateDirectoryTypeRoots(scopeValue),
            ContextMenuSceneKind.CustomRegistryPath => CreateCustomRegistryPathRoots(scopeValue),
            _ => []
        };
    }

    private static IEnumerable<RegistryRootDescriptor> CreateShellSceneRoots(
        ContextMenuCategory category,
        string basePath,
        RegistryRootInstanceScope instanceScope = RegistryRootInstanceScope.AllKnownInstances,
        string? diagnosticSource = null)
    {
        yield return new RegistryRootDescriptor(
            category,
            $@"{basePath}\shell",
            ContextMenuEntryKind.ShellVerb,
            InstanceScope: instanceScope,
            DiagnosticSource: diagnosticSource);
        yield return new RegistryRootDescriptor(
            category,
            $@"{basePath}\shellex\ContextMenuHandlers",
            ContextMenuEntryKind.ShellExtension,
            InstanceScope: instanceScope,
            DiagnosticSource: diagnosticSource);
        yield return new RegistryRootDescriptor(
            category,
            $@"{basePath}\shellex\-ContextMenuHandlers",
            ContextMenuEntryKind.ShellExtension,
            $@"{basePath}\shellex\ContextMenuHandlers",
            true,
            instanceScope,
            diagnosticSource);
    }

    private static IEnumerable<RegistryRootDescriptor> CreateCustomExtensionRoots(string? scopeValue, BackendUserContext? userContext)
    {
        foreach (var associatedRoot in ResolveAssociatedClassRootsForExtension(scopeValue, userContext))
        {
            foreach (var root in CreateShellSceneRoots(
                         ContextMenuCategory.File,
                         associatedRoot.ClassRoot,
                         RegistryRootInstanceScope.MachineAndFrontendUser,
                         associatedRoot.SourcesText))
            {
                yield return root;
            }
        }
    }

    private static IEnumerable<RegistryRootDescriptor> CreateRelatedFileTypeRoots(BackendUserContext? userContext)
    {
        var classRoots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        CollectRelatedFileTypeClassRoots(Registry.LocalMachine, @"SOFTWARE\Classes", classRoots);
        if (userContext is not null)
        {
            CollectRelatedFileTypeClassRoots(Registry.Users, $@"{userContext.Sid}\Software\Classes", classRoots);
        }

        foreach (var classRoot in classRoots.OrderBy(static root => root, StringComparer.OrdinalIgnoreCase))
        {
            foreach (var root in CreateShellSceneRoots(
                         ContextMenuCategory.File,
                         classRoot,
                         RegistryRootInstanceScope.MachineAndFrontendUser,
                         "FileTypeBatch"))
            {
                yield return root;
            }
        }
    }

    private static void CollectRelatedFileTypeClassRoots(
        RegistryKey hive,
        string classesBasePath,
        ISet<string> classRoots)
    {
        using var classesRoot = hive.OpenSubKey(classesBasePath, writable: false);
        if (classesRoot is null)
        {
            return;
        }

        foreach (var subKeyName in classesRoot.GetSubKeyNames())
        {
            if (string.Equals(subKeyName, "SystemFileAssociations", StringComparison.OrdinalIgnoreCase))
            {
                CollectSystemFileAssociationRoots(classesRoot, classRoots);
                continue;
            }

            if (!IsRelatedFileTypeClassRootName(subKeyName))
            {
                continue;
            }

            if (HasAnyContextMenuSubkeyInClassesRoot(hive, classesBasePath, subKeyName))
            {
                classRoots.Add(subKeyName);
            }
        }
    }

    private static void CollectSystemFileAssociationRoots(RegistryKey classesRoot, ISet<string> classRoots)
    {
        using var associationsRoot = classesRoot.OpenSubKey("SystemFileAssociations", writable: false);
        if (associationsRoot is null)
        {
            return;
        }

        foreach (var associationName in associationsRoot.GetSubKeyNames())
        {
            var classRoot = $@"SystemFileAssociations\{associationName}";
            if (HasAnyContextMenuSubkey(associationsRoot, associationName))
            {
                classRoots.Add(classRoot);
            }
        }
    }

    private static bool HasAnyContextMenuSubkey(RegistryKey root, string classRoot)
    {
        foreach (var relativeSubPath in ContextMenuSubRootRelativePaths)
        {
            using var key = root.OpenSubKey($@"{classRoot}\{relativeSubPath}", writable: false);
            if (key is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsRelatedFileTypeClassRootName(string classRoot)
    {
        if (string.IsNullOrWhiteSpace(classRoot))
        {
            return false;
        }

        if (classRoot.StartsWith(".", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return !classRoot.Contains('\\', StringComparison.Ordinal)
               && !FileTypeBatchExcludedClassRoots.Contains(classRoot);
    }

    private static readonly HashSet<string> FileTypeBatchExcludedClassRoots = new(StringComparer.OrdinalIgnoreCase)
    {
        "*",
        "AllFilesystemObjects",
        "Directory",
        "Directory.Background",
        "Drive",
        "Folder",
        "LibraryFolder",
        "UserLibraryFolder",
        "DesktopBackground",
        "CLSID",
        "Interface",
        "TypeLib",
        "AppID",
        "Applications",
        "SystemFileAssociations",
        "PackagedCom",
        "Protocols"
    };

    private static IEnumerable<RegistryRootDescriptor> CreatePerceivedTypeRoots(string? scopeValue)
    {
        if (string.IsNullOrWhiteSpace(scopeValue))
        {
            yield break;
        }

        foreach (var root in CreateShellSceneRoots(
                     ContextMenuCategory.File,
                     $@"SystemFileAssociations\{scopeValue.Trim()}",
                     RegistryRootInstanceScope.MachineAndFrontendUser))
        {
            yield return root;
        }
    }

    private static IEnumerable<RegistryRootDescriptor> CreateDirectoryTypeRoots(string? scopeValue)
    {
        if (string.IsNullOrWhiteSpace(scopeValue))
        {
            yield break;
        }

        foreach (var root in CreateShellSceneRoots(ContextMenuCategory.Directory, $@"SystemFileAssociations\Directory.{scopeValue.Trim()}"))
        {
            yield return root;
        }
    }

    private static IEnumerable<RegistryRootDescriptor> CreateCustomRegistryPathRoots(string? scopeValue)
    {
        var relativePath = NormalizeClassesRootRelativePath(scopeValue);
        if (string.IsNullOrWhiteSpace(relativePath))
        {
            yield break;
        }

        if (relativePath.EndsWith(@"\shell", StringComparison.OrdinalIgnoreCase))
        {
            yield return new RegistryRootDescriptor(ContextMenuCategory.File, relativePath, ContextMenuEntryKind.ShellVerb);
            yield break;
        }

        if (relativePath.EndsWith(@"\ContextMenuHandlers", StringComparison.OrdinalIgnoreCase))
        {
            yield return new RegistryRootDescriptor(ContextMenuCategory.File, relativePath, ContextMenuEntryKind.ShellExtension);
            yield break;
        }

        if (relativePath.EndsWith(@"\-ContextMenuHandlers", StringComparison.OrdinalIgnoreCase))
        {
            yield return new RegistryRootDescriptor(
                ContextMenuCategory.File,
                relativePath,
                ContextMenuEntryKind.ShellExtension,
                relativePath.Replace(@"\-ContextMenuHandlers", @"\ContextMenuHandlers", StringComparison.OrdinalIgnoreCase),
                true);
            yield break;
        }

        foreach (var root in CreateShellSceneRoots(ContextMenuCategory.File, relativePath))
        {
            yield return root;
        }
    }

    internal static IReadOnlyList<AssociatedClassRoot> ResolveAssociatedClassRootsForExtension(
        string? scopeValue,
        BackendUserContext? userContext)
    {
        var extension = NormalizeExtension(scopeValue);
        if (string.IsNullOrWhiteSpace(extension))
        {
            return [];
        }

        var roots = new Dictionary<string, AssociatedClassRootBuilder>(StringComparer.OrdinalIgnoreCase);
        AddAssociatedClassRoot(roots, $@"SystemFileAssociations\{extension}", AssociatedClassRootSource.SystemFileAssociations);
        AddAssociatedClassRoot(roots, extension, AssociatedClassRootSource.ExtensionKey);

        if (userContext is not null)
        {
            using var userClasses = OpenUserClassesRootForRead(userContext);
            ReadExtensionDefaultProgId(userClasses, extension, AssociatedClassRootSource.DefaultProgIdUser, roots);
            ReadExtensionOpenWithProgIds(userClasses, extension, AssociatedClassRootSource.ExtensionOpenWithProgidsUser, roots);

            using var fileExtsKey = OpenUserFileExtsExtensionKey(userContext, extension);
            ReadUserChoiceProgId(fileExtsKey, roots);
            ReadFileExtsOpenWithProgIds(fileExtsKey, roots);
        }

        using (var machineClasses = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes", writable: false))
        {
            ReadExtensionDefaultProgId(machineClasses, extension, AssociatedClassRootSource.DefaultProgIdMachine, roots);
            ReadExtensionOpenWithProgIds(machineClasses, extension, AssociatedClassRootSource.ExtensionOpenWithProgidsMachine, roots);
        }

        return roots.Values
            .Where(builder => HasAnyContextMenuSubkey(builder.ClassRoot, userContext))
            .Select(static builder => builder.ToAssociatedClassRoot())
            .OrderBy(static root => root.ClassRoot, StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    private static void ReadExtensionDefaultProgId(
        RegistryKey? classesRoot,
        string extension,
        AssociatedClassRootSource source,
        IDictionary<string, AssociatedClassRootBuilder> roots)
    {
        using var extensionKey = classesRoot?.OpenSubKey(extension, writable: false);
        var progId = extensionKey?.GetValue(null)?.ToString();
        AddAssociatedClassRoot(roots, progId, source);
    }

    private static void ReadExtensionOpenWithProgIds(
        RegistryKey? classesRoot,
        string extension,
        AssociatedClassRootSource source,
        IDictionary<string, AssociatedClassRootBuilder> roots)
    {
        foreach (var reference in ReadOpenWithProgIdReferences(classesRoot, extension))
        {
            AddAssociatedClassRoot(roots, reference.ProgId, source);
        }
    }

    private static void ReadUserChoiceProgId(
        RegistryKey? fileExtsExtensionKey,
        IDictionary<string, AssociatedClassRootBuilder> roots)
    {
        using var userChoiceKey = fileExtsExtensionKey?.OpenSubKey("UserChoice", writable: false);
        AddAssociatedClassRoot(
            roots,
            userChoiceKey?.GetValue("ProgId")?.ToString(),
            AssociatedClassRootSource.FileExtsUserChoice);
    }

    private static void ReadFileExtsOpenWithProgIds(
        RegistryKey? fileExtsExtensionKey,
        IDictionary<string, AssociatedClassRootBuilder> roots)
    {
        foreach (var reference in ReadOpenWithProgIdReferences(fileExtsExtensionKey))
        {
            AddAssociatedClassRoot(roots, reference.ProgId, AssociatedClassRootSource.FileExtsOpenWithProgids);
        }
    }

    // Shared unfiltered association evidence. The classic resolver applies its
    // context-menu eligibility filter later; OpenWith must retain command-less ProgIDs.
    internal static IReadOnlyList<OpenWithProgIdReference> ReadOpenWithProgIdReferences(RegistryKey? parent, string? extension = null)
    {
        using var key = parent?.OpenSubKey(extension is null ? "OpenWithProgids" : $@"{extension}\OpenWithProgids");
        return key is null ? [] : key.GetValueNames().Select(id => new OpenWithProgIdReference(id, key.Name)).ToArray();
    }

    internal sealed record OpenWithProgIdReference(string ProgId, string SourcePath);

    private static void AddAssociatedClassRoot(
        IDictionary<string, AssociatedClassRootBuilder> roots,
        string? classRoot,
        AssociatedClassRootSource source)
    {
        var normalized = NormalizeClassesRootRelativePath(classRoot);
        if (string.IsNullOrWhiteSpace(normalized)
            || (normalized.Contains('\\', StringComparison.Ordinal)
                && source != AssociatedClassRootSource.SystemFileAssociations)
            || normalized.Equals("Applications", StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        if (!roots.TryGetValue(normalized, out var builder))
        {
            builder = new AssociatedClassRootBuilder(normalized);
            roots[normalized] = builder;
        }

        builder.AddSource(source);
    }

    private static bool HasAnyContextMenuSubkey(string classRoot, BackendUserContext? userContext)
    {
        return HasAnyContextMenuSubkeyInClassesRoot(Registry.LocalMachine, @"SOFTWARE\Classes", classRoot)
               || (userContext is not null
                   && HasAnyContextMenuSubkeyInClassesRoot(Registry.Users, $@"{userContext.Sid}\Software\Classes", classRoot));
    }

    private static bool HasAnyContextMenuSubkeyInClassesRoot(RegistryKey hive, string classesBasePath, string classRoot)
    {
        foreach (var relativeSubPath in ContextMenuSubRootRelativePaths)
        {
            using var key = hive.OpenSubKey($@"{classesBasePath}\{classRoot}\{relativeSubPath}", writable: false);
            if (key is not null)
            {
                return true;
            }
        }

        return false;
    }

    private static RegistryKey? OpenUserClassesRootForRead(BackendUserContext userContext)
    {
        using var userBaseKey = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
        return userBaseKey?.OpenSubKey(UserClassesPath, writable: false);
    }

    private static RegistryKey? OpenUserFileExtsExtensionKey(BackendUserContext userContext, string extension)
    {
        using var userBaseKey = Registry.Users.OpenSubKey(userContext.Sid, writable: false);
        return userBaseKey?.OpenSubKey(
            $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\{extension}",
            writable: false);
    }

    private static string? NormalizeExtension(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var extension = value.Trim();
        if (!extension.StartsWith('.'))
        {
            extension = "." + extension;
        }

        return extension;
    }

    private static FileTypeBatchMatchKind GetFileTypeBatchMatch(ContextMenuEntry source, ContextMenuEntry entry)
    {
        if (entry.IsWindows11ContextMenu || entry.EntryKind != source.EntryKind)
        {
            return FileTypeBatchMatchKind.None;
        }

        return source.EntryKind switch
        {
            ContextMenuEntryKind.ShellVerb => GetShellVerbBatchMatch(source, entry),
            ContextMenuEntryKind.ShellExtension when !string.IsNullOrWhiteSpace(source.HandlerClsid)
                && string.Equals(source.HandlerClsid, entry.HandlerClsid, StringComparison.OrdinalIgnoreCase)
                => FileTypeBatchMatchKind.ExactAction,
            _ => FileTypeBatchMatchKind.None
        };
    }

    private static FileTypeBatchMatchKind GetShellVerbBatchMatch(ContextMenuEntry source, ContextMenuEntry entry)
    {
        if (string.Equals(source.BackendRegistryPath, entry.BackendRegistryPath, StringComparison.OrdinalIgnoreCase))
            return FileTypeBatchMatchKind.ExactAction;
        var sameKey = string.Equals(source.KeyName, entry.KeyName, StringComparison.OrdinalIgnoreCase);
        // FilePath may have been inferred from an icon, resource or service-side
        // environment. Only the command target is evidence for a verb match.
        var sourceTarget = NormalizeExecutableIdentity(ExtractCommandExecutablePath(source.CommandText));
        var target = NormalizeExecutableIdentity(ExtractCommandExecutablePath(entry.CommandText));
        var sameTarget = sourceTarget is not null && string.Equals(sourceTarget, target, StringComparison.OrdinalIgnoreCase);
        if (sameTarget && sourceTarget is not null && !IsGenericCommandLauncher(sourceTarget))
            return sameKey ? FileTypeBatchMatchKind.ExactAction : FileTypeBatchMatchKind.SameModule;
        if (sameKey && string.Equals(source.CommandText, entry.CommandText, StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(source.CommandText))
            return FileTypeBatchMatchKind.ExactAction;
        var sourceFamily = GetRegistrationFamily(source.KeyName);
        return sourceFamily is not null && string.Equals(sourceFamily, GetRegistrationFamily(entry.KeyName), StringComparison.OrdinalIgnoreCase)
            ? FileTypeBatchMatchKind.RegistrationFamilyCandidate
            : FileTypeBatchMatchKind.None;
    }

    private static string? GetRegistrationFamily(string keyName)
    {
        var match = System.Text.RegularExpressions.Regex.Match(keyName,
            @"^(?<family>.+?)\d+_[^_]+$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return match.Success && match.Groups["family"].Length >= 4 ? match.Groups["family"].Value : null;
    }

    private static bool IsGenericCommandLauncher(string path)
    {
        var file = Path.GetFileName(path);
        return file.Equals("rundll32.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("cmd.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase)
            || file.Equals("explorer.exe", StringComparison.OrdinalIgnoreCase);
    }

    private static string? ReadFileTypeBatchFingerprint(string path)
    {
        using var key = OpenRegistryKey(path, writable: false);
        return key is null ? null : ComputeRegistryKeyTreeFingerprint(key);
    }

    private static bool IsAuthenticatedFileTypeBatchSource(string? path, BackendUserContext userContext)
        => !string.IsNullOrWhiteSpace(path)
           && (path.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase)
           || path.StartsWith($@"HKEY_USERS\{userContext.Sid}\Software\Classes\", StringComparison.OrdinalIgnoreCase));

    private static bool IsSupportedFileTypeBatchRoot(string stablePath)
    {
        var suffix = ContextMenuSubRootRelativePaths.FirstOrDefault(relative =>
            stablePath.EndsWith("\\" + relative, StringComparison.OrdinalIgnoreCase));
        if (suffix is null) return false;
        var classRoot = stablePath[..^(suffix.Length + 1)];
        if (classRoot.StartsWith(@"SystemFileAssociations\", StringComparison.OrdinalIgnoreCase))
            return classRoot.Length > @"SystemFileAssociations\".Length
                && !classRoot[@"SystemFileAssociations\".Length..].Contains('\\');
        return IsRelatedFileTypeClassRootName(classRoot);
    }

    private static string GetFileTypeBatchPhysicalId(string logicalId, string path)
    {
        var bytes = System.Security.Cryptography.SHA256.HashData(
            System.Text.Encoding.UTF8.GetBytes(path.ToUpperInvariant()));
        return $"{logicalId}|@{Convert.ToHexString(bytes)}";
    }

    private static int GetFileTypeBatchMarkerIndex(string id)
    {
        var marker = id.LastIndexOf("|@", StringComparison.Ordinal);
        return marker >= 0 && id.Length - marker - 2 == 64
            && id[(marker + 2)..].All(static character => char.IsAsciiHexDigit(character))
            ? marker : -1;
    }

    private static bool IsProtectedFileTypeDeleteItem(ContextMenuEntry entry)
    {
        return entry.Category == ContextMenuCategory.File
               && entry.EntryKind == ContextMenuEntryKind.ShellVerb
               && (string.Equals(entry.KeyName, "open", StringComparison.OrdinalIgnoreCase)
                   || string.Equals(entry.KeyName, "edit", StringComparison.OrdinalIgnoreCase));
    }

    private static string? NormalizeExecutableIdentity(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return null;
        }

        var expanded = path.Trim().Trim('"');
        // LocalSystem must not expand a frontend user's variables. Unresolved
        // variables are insufficient for automatic module identity.
        if (string.IsNullOrWhiteSpace(expanded) || expanded.Contains('%'))
        {
            return null;
        }

        try
        {
            return Path.IsPathFullyQualified(expanded)
                ? Path.GetFullPath(expanded).TrimEnd('\\')
                : null;
        }
        catch
        {
            return null;
        }
    }

    private static readonly Regex FileTypeBatchCommandTargetRegex = new(
        "^(?:\\\"(?<path>[^\\\"]+\\.(?:exe|dll))\\\"|(?<path>.+?\\.(?:exe|dll)))(?=\\s|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

    private static string? ExtractCommandExecutablePath(string? commandText)
    {
        if (string.IsNullOrWhiteSpace(commandText))
        {
            return null;
        }

        var match = FileTypeBatchCommandTargetRegex.Match(commandText.Trim());
        return match.Success ? match.Groups["path"].Value : null;
    }

    private const string UserClassesPath = @"Software\Classes";

    private static RegistryKey GetUserRegistryRoot(BackendUserContext context, bool writable)
    {
        if (string.IsNullOrWhiteSpace(context.Sid))
        {
            throw new InvalidOperationException("The frontend user SID is not available.");
        }

        return Registry.Users.OpenSubKey(context.Sid, writable)
            ?? throw new InvalidOperationException("The current user's registry hive is not available.");
    }

    private static RegistryKey GetUserClassesRoot(BackendUserContext context, bool writable)
    {
        var userBaseKey = GetUserRegistryRoot(context, writable: true);
        return userBaseKey.OpenSubKey(UserClassesPath, writable)
            ?? userBaseKey.CreateSubKey(UserClassesPath, writable: true)
            ?? throw new InvalidOperationException("Unable to open or create the frontend user's Software\\Classes key.");
    }

    private static RegistryKey CreateUserClassesSubKey(BackendUserContext context, string relativePath)
    {
        using var userClasses = GetUserClassesRoot(context, writable: true);
        return userClasses.CreateSubKey(relativePath, writable: true)
            ?? throw new InvalidOperationException(
                $"Unable to create per-user registry key: HKEY_USERS\\{context.Sid}\\{UserClassesPath}\\{relativePath}.");
    }

    private static RegistryKey? OpenUserClassesSubKey(BackendUserContext context, string relativePath, bool writable)
    {
        using var userClasses = GetUserClassesRoot(context, writable: true);
        return userClasses.OpenSubKey(relativePath, writable);
    }

    private static void DeleteUserClassesSubKeyTree(BackendUserContext context, string relativePath)
    {
        using var userClasses = GetUserClassesRoot(context, writable: true);
        try
        {
            userClasses.DeleteSubKeyTree(relativePath, throwOnMissingSubKey: false);
        }
        catch (ArgumentException)
        {
            // Key does not exist; nothing to delete.
        }
    }

    private static string? NormalizeClassesRootRelativePath(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var path = value.Trim()
            .Replace('/', '\\')
            .Trim('\\');

        const string longPrefix = @"HKEY_CLASSES_ROOT\";
        const string shortPrefix = @"HKCR\";

        if (path.StartsWith(longPrefix, StringComparison.OrdinalIgnoreCase))
        {
            path = path[longPrefix.Length..];
        }
        else if (path.StartsWith(shortPrefix, StringComparison.OrdinalIgnoreCase))
        {
            path = path[shortPrefix.Length..];
        }

        return string.IsNullOrWhiteSpace(path) ? null : path;
    }

    private async Task<ContextMenuEntry> SelectAndNormalizeActualEntryAsync(
        IReadOnlyList<ContextMenuEntry> entries,
        bool? desiredEnabled,
        bool repairDuplicateContainers,
        CancellationToken cancellationToken)
    {
        if (entries.Count == 1)
        {
            return entries[0];
        }

        var activeEntries = entries
            .Where(static entry => entry.EntryKind == ContextMenuEntryKind.ShellExtension
                                   && !IsDisabledContainerEntry(entry))
            .ToArray();
        var disabledEntries = entries
            .Where(static entry => entry.EntryKind == ContextMenuEntryKind.ShellExtension
                                   && IsDisabledContainerEntry(entry))
            .ToArray();

        if (activeEntries.Length == 0 || disabledEntries.Length == 0)
        {
            // Multiple machine/user registrations on the same side are valid
            // physical copies of one logical item. Preserve the old selection
            // behavior and leave all of them intact.
            return entries[^1];
        }

        var hasActiveTimestamp = TryGetNewestRegistryWriteTimeUtc(activeEntries, out var newestActiveWriteUtc);
        var hasDisabledTimestamp = TryGetNewestRegistryWriteTimeUtc(disabledEntries, out var newestDisabledWriteUtc);
        var keepEnabled = SelectEnabledSideForDuplicate(
            hasActiveTimestamp ? newestActiveWriteUtc : null,
            hasDisabledTimestamp ? newestDisabledWriteUtc : null,
            desiredEnabled);
        var keptEntries = keepEnabled ? activeEntries : disabledEntries;
        var obsoleteEntries = keepEnabled ? disabledEntries : activeEntries;
        var selected = SelectNewestPhysicalEntry(keptEntries);

        if (!repairDuplicateContainers)
        {
            return selected;
        }

        using (var keptVerification = OpenRegistryKey(selected.BackendRegistryPath, writable: false))
        {
            if (keptVerification is null)
            {
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"ClassicShellExtensionDuplicateAutoRepairFailed: ItemId={selected.Id}, KeptEnabled={keepEnabled}, " +
                    $"KeptPath={selected.BackendRegistryPath}, ObsoletePath=<none>, Exception=The selected newer registration disappeared before cleanup.",
                    cancellationToken);
                return selected;
            }
        }

        var removedPaths = new List<string>();
        var failedPaths = new List<string>();
        foreach (var obsolete in obsoleteEntries)
        {
            try
            {
                DeleteRegistryKeyTree(obsolete.BackendRegistryPath);
                using var verification = OpenRegistryKey(obsolete.BackendRegistryPath, writable: false);
                if (verification is not null)
                {
                    throw new InvalidOperationException("The obsolete registration still exists after deletion.");
                }

                removedPaths.Add(obsolete.BackendRegistryPath);
            }
            catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or SecurityException or InvalidOperationException)
            {
                failedPaths.Add(obsolete.BackendRegistryPath);
                await _logger.LogAsync(
                    RuntimeLogLevel.Warning,
                    $"ClassicShellExtensionDuplicateAutoRepairFailed: ItemId={selected.Id}, KeptEnabled={keepEnabled}, " +
                    $"KeptPath={selected.BackendRegistryPath}, ObsoletePath={obsolete.BackendRegistryPath}, Exception={ex.Message}.",
                    cancellationToken);
            }
        }

        if (removedPaths.Count > 0)
        {
            var selectionReason = hasActiveTimestamp && hasDisabledTimestamp
                && newestActiveWriteUtc != newestDisabledWriteUtc
                    ? "LastWriteTime"
                    : desiredEnabled is not null
                        ? "PersistedDesiredStateFallback"
                        : "ActiveContainerFallback";
            await _logger.LogAsync(
                $"ClassicShellExtensionDuplicateAutoRepaired: ItemId={selected.Id}, KeptEnabled={keepEnabled}, " +
                $"SelectionReason={selectionReason}, ActiveLastWriteUtc={FormatRegistryWriteTime(hasActiveTimestamp, newestActiveWriteUtc)}, " +
                $"DisabledLastWriteUtc={FormatRegistryWriteTime(hasDisabledTimestamp, newestDisabledWriteUtc)}, " +
                $"KeptPath={selected.BackendRegistryPath}, RemovedPaths={string.Join(";", removedPaths)}, " +
                $"FailedPaths={string.Join(";", failedPaths)}.",
                cancellationToken);
            ShellChangeNotifier.NotifyAssociationsChanged();
        }

        // The newer physical side is authoritative. A failed cleanup is retried
        // on the next persisted snapshot and is logged, but it is not presented
        // as the misleading saved-state consistency warning.
        return selected with
        {
            HasConsistencyIssue = false,
            ConsistencyIssue = null
        };
    }

    internal static bool SelectEnabledSideForDuplicate(
        DateTimeOffset? newestActiveWriteUtc,
        DateTimeOffset? newestDisabledWriteUtc,
        bool? desiredEnabled)
    {
        if (newestActiveWriteUtc is not null
            && newestDisabledWriteUtc is not null
            && newestActiveWriteUtc != newestDisabledWriteUtc)
        {
            return newestActiveWriteUtc > newestDisabledWriteUtc;
        }

        return desiredEnabled ?? true;
    }

    private static ContextMenuEntry SelectNewestPhysicalEntry(IReadOnlyList<ContextMenuEntry> entries)
    {
        ContextMenuEntry? selected = null;
        DateTimeOffset? selectedWriteUtc = null;
        foreach (var entry in entries)
        {
            if (!TryGetRegistryWriteTimeUtc(entry.BackendRegistryPath, out var writeUtc))
            {
                selected ??= entry;
                continue;
            }

            if (selectedWriteUtc is null || writeUtc > selectedWriteUtc)
            {
                selected = entry;
                selectedWriteUtc = writeUtc;
            }
        }

        return selected ?? entries[^1];
    }

    private static bool TryGetNewestRegistryWriteTimeUtc(
        IReadOnlyList<ContextMenuEntry> entries,
        out DateTimeOffset newestWriteUtc)
    {
        newestWriteUtc = default;
        foreach (var entry in entries)
        {
            if (!TryGetRegistryWriteTimeUtc(entry.BackendRegistryPath, out var writeUtc))
            {
                return false;
            }

            if (writeUtc > newestWriteUtc)
            {
                newestWriteUtc = writeUtc;
            }
        }

        return entries.Count > 0;
    }

    internal static bool TryGetRegistryWriteTimeUtc(string registryPath, out DateTimeOffset writeUtc)
    {
        writeUtc = default;
        try
        {
            using var key = OpenRegistryKey(registryPath, writable: false);
            if (key is null
                || RegQueryInfoKey(
                    key.Handle.DangerousGetHandle(),
                    null,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    out var lastWriteFileTime) != 0)
            {
                return false;
            }

            writeUtc = DateTimeOffset.FromFileTime(lastWriteFileTime).ToUniversalTime();
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or SecurityException)
        {
            return false;
        }
    }

    private static string FormatRegistryWriteTime(bool available, DateTimeOffset value)
        => available ? value.ToString("O", CultureInfo.InvariantCulture) : "<unavailable>";

    private static ContextMenuEntry? SelectPreferredDeleteCandidate(IEnumerable<ContextMenuEntry> candidates)
    {
        return candidates
            .Where(static entry => entry.IsPresentInRegistry && !entry.IsDeleted)
            .OrderBy(static entry => entry.BackendRegistryPath.StartsWith(@"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(static entry => IsDisabledContainerEntry(entry) ? 1 : 0)
            .FirstOrDefault();
    }

    private static bool IsWpsOfficeSyntheticId(string? itemId)
        => !string.IsNullOrWhiteSpace(itemId)
           && itemId.StartsWith("special:wps-", StringComparison.OrdinalIgnoreCase);

    internal static bool HasWpsOfficeSyntheticBaseline(IEnumerable<PersistedContextMenuState> states)
        => states.Any(static state => !state.IsDeleted && IsWpsOfficeSyntheticSource(state.SourceRootPath));

    private static bool IsWpsOfficeSyntheticSource(string? sourceRootPath)
        => string.Equals(sourceRootPath, "special:wps-office-coexistence", StringComparison.OrdinalIgnoreCase);

    private static bool IsDisabledContainerEntry(ContextMenuEntry entry)
    {
        return entry.RegistryPath.Contains(@"\-ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase)
               || entry.BackendRegistryPath.Contains(@"\-ContextMenuHandlers\", StringComparison.OrdinalIgnoreCase);
    }

    private async Task LogCustomExtensionSceneDiagnosticsAsync(
        ContextMenuSceneKind sceneKind,
        string? scopeValue,
        BackendUserContext? userContext,
        IReadOnlyList<RegistryRootDescriptor> roots,
        IReadOnlyList<ContextMenuEntry> entries,
        CancellationToken cancellationToken)
    {
        if (sceneKind != ContextMenuSceneKind.CustomExtension)
        {
            return;
        }

        var extension = NormalizeExtension(scopeValue) ?? string.Empty;
        var associatedRoots = roots
            .Select(static root => TrimContextMenuSubRoot(root.StableRelativePath))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(static root => root, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        var rootSources = roots
            .GroupBy(static root => TrimContextMenuSubRoot(root.StableRelativePath), StringComparer.OrdinalIgnoreCase)
            .Select(group =>
            {
                var sources = group
                    .Select(static root => root.DiagnosticSource)
                    .Where(static source => !string.IsNullOrWhiteSpace(source))
                    .Distinct(StringComparer.OrdinalIgnoreCase);
                var count = entries.Count(entry => group.Any(root => string.Equals(entry.SourceRootPath, root.StableRelativePath, StringComparison.OrdinalIgnoreCase)));
                var itemKeys = entries
                    .Where(entry => group.Any(root => string.Equals(entry.SourceRootPath, root.StableRelativePath, StringComparison.OrdinalIgnoreCase)))
                    .Select(static entry => entry.KeyName)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .OrderBy(static key => key, StringComparer.OrdinalIgnoreCase);
                return $"Root={group.Key}, Sources={string.Join("|", sources)}, EntryCount={count}, Items={string.Join("|", itemKeys)}";
            });

        await _logger.LogAsync(
            $"CustomExtensionSceneSnapshot: Extension={extension}, FrontendSid={DiagnosticLogFormatter.FormatSid(userContext)}, AssociatedRoots={string.Join("|", associatedRoots)}, RootDetails=[{string.Join("; ", rootSources)}].",
            cancellationToken);
    }

    private static string TrimContextMenuSubRoot(string relativePath)
    {
        foreach (var suffix in ContextMenuSubRootRelativePaths)
        {
            if (relativePath.EndsWith($@"\{suffix}", StringComparison.OrdinalIgnoreCase))
            {
                return relativePath[..^(suffix.Length + 1)];
            }
        }

        return relativePath;
    }

    private static ContextMenuCategory DetermineCategoryFromPath(string stableRelativePath)
    {
        var match = MonitoredRoots.FirstOrDefault(root =>
            stableRelativePath.StartsWith(root.StableRelativePath, StringComparison.OrdinalIgnoreCase)
            || stableRelativePath.StartsWith(root.RelativePath, StringComparison.OrdinalIgnoreCase));

        if (match is not null)
        {
            return match.Category;
        }

        if (stableRelativePath.StartsWith(@"Directory\Background", StringComparison.OrdinalIgnoreCase))
        {
            return ContextMenuCategory.DirectoryBackground;
        }

        if (stableRelativePath.StartsWith(@"DesktopBackground", StringComparison.OrdinalIgnoreCase))
        {
            return ContextMenuCategory.DesktopBackground;
        }

        if (stableRelativePath.StartsWith(@"Drive", StringComparison.OrdinalIgnoreCase))
        {
            return ContextMenuCategory.Drive;
        }

        if (stableRelativePath.StartsWith(@"LibraryFolder", StringComparison.OrdinalIgnoreCase)
            || stableRelativePath.StartsWith(@"UserLibraryFolder", StringComparison.OrdinalIgnoreCase))
        {
            return ContextMenuCategory.Library;
        }

        return ContextMenuCategory.File;
    }

    private static IEnumerable<RegistryRootInstance> EnumerateRootInstances(
        RegistryRootInstanceScope scope = RegistryRootInstanceScope.AllKnownInstances,
        BackendUserContext? userContext = null)
    {
        yield return new RegistryRootInstance(
            Registry.LocalMachine,
            @"SOFTWARE\Classes",
            @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes");

        if (scope == RegistryRootInstanceScope.MachineAndFrontendUser)
        {
            if (userContext is not null)
            {
                yield return new RegistryRootInstance(
                    Registry.Users,
                    $@"{userContext.Sid}\Software\Classes",
                    $@"HKEY_USERS\{userContext.Sid}\Software\Classes");
            }

            yield break;
        }

        foreach (var userSid in Registry.Users.GetSubKeyNames()
                     .Where(static sid => sid.StartsWith("S-1-5-21-", StringComparison.OrdinalIgnoreCase)
                                          && !sid.EndsWith("_Classes", StringComparison.OrdinalIgnoreCase))
                     .OrderBy(static sid => sid, StringComparer.OrdinalIgnoreCase))
        {
            yield return new RegistryRootInstance(
                Registry.Users,
                $@"{userSid}\Software\Classes",
                $@"HKEY_USERS\{userSid}\Software\Classes");
        }
    }

    private static void WriteDetailedEditRegistryValue(
        string fullPath,
        string keyName,
        string? valueKind,
        string? value,
        string? userSid)
    {
        var kind = ParseDetailedEditRegistryValueKind(valueKind);
        var (baseKey, subPath) = OpenDetailedEditRegistryBaseKey(fullPath, userSid);
        using var key = baseKey.CreateSubKey(subPath, writable: true)
            ?? throw new InvalidOperationException($"Unable to open {fullPath} for writing.");

        if (value is null)
        {
            key.DeleteValue(keyName, throwOnMissingValue: false);
            return;
        }

        object boxedValue = kind switch
        {
            RegistryValueKind.DWord => int.Parse(value, CultureInfo.InvariantCulture),
            RegistryValueKind.QWord => long.Parse(value, CultureInfo.InvariantCulture),
            RegistryValueKind.Binary => ConvertToBinary(value),
            RegistryValueKind.MultiString => value.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            _ => value
        };

        key.SetValue(keyName, boxedValue, kind);
    }

    private static RegistryValueKind ParseDetailedEditRegistryValueKind(string? valueKind)
    {
        if (string.IsNullOrWhiteSpace(valueKind))
        {
            return RegistryValueKind.String;
        }

        return Enum.TryParse<RegistryValueKind>(valueKind, ignoreCase: true, out var parsed)
            ? parsed
            : throw new InvalidOperationException($"Unsupported registry value kind: {valueKind}");
    }

    private static (RegistryKey BaseKey, string SubPath) OpenDetailedEditRegistryBaseKey(
        string fullPath,
        string? userSid)
    {
        var normalized = fullPath.Replace('/', '\\').Trim();
        var separatorIndex = normalized.IndexOf('\\');
        var root = separatorIndex >= 0 ? normalized[..separatorIndex] : normalized;
        var subPath = separatorIndex >= 0 ? normalized[(separatorIndex + 1)..] : string.Empty;

        return root.ToUpperInvariant() switch
        {
            "HKEY_CLASSES_ROOT" or "HKCR" => (Registry.ClassesRoot, subPath),
            "HKEY_CURRENT_USER" or "HKCU" when !string.IsNullOrWhiteSpace(userSid)
                => (Registry.Users, $@"{userSid}\{subPath}"),
            "HKEY_CURRENT_USER" or "HKCU"
                => throw new InvalidOperationException("HKCU detailed edit writes require the frontend user SID."),
            "HKEY_LOCAL_MACHINE" or "HKLM" => (Registry.LocalMachine, subPath),
            "HKEY_USERS" or "HKU" => (Registry.Users, subPath),
            _ => throw new InvalidOperationException($"Unsupported registry root: {fullPath}")
        };
    }

    internal static RegistryKey? OpenRegistryKey(string absoluteRegistryPath, bool writable)
    {
        if (TrySplitAbsoluteRegistryPath(absoluteRegistryPath, out var rootKey, out var subPath))
        {
            return rootKey.OpenSubKey(subPath, writable);
        }

        return Registry.ClassesRoot.OpenSubKey(absoluteRegistryPath, writable);
    }

    private static RegistryKey? CreateRegistrySubKey(string absoluteRegistryPath, bool writable)
    {
        if (TrySplitAbsoluteRegistryPath(absoluteRegistryPath, out var rootKey, out var subPath))
        {
            return rootKey.CreateSubKey(subPath, writable);
        }

        return Registry.ClassesRoot.CreateSubKey(absoluteRegistryPath, writable);
    }

    private static void DeleteRegistryKeyTree(string absoluteRegistryPath)
    {
        if (!TrySplitAbsoluteRegistryPath(absoluteRegistryPath, out var rootKey, out var subPath))
        {
            rootKey = Registry.ClassesRoot;
            subPath = absoluteRegistryPath;
        }

        ArgumentException.ThrowIfNullOrWhiteSpace(subPath);

        // DeleteSubKeyTree first requests value-write access and silently treats a
        // denied open as a missing key. Deleting a key only needs read/enumeration
        // and DELETE rights; it must not clear values before deleting the key.
        // Check the entire tree before deleting any children so a known DELETE
        // denial cannot leave a partially stripped registration behind.
        var deletionPaths = new List<string>();
        CollectDeletionPaths(subPath);
        foreach (var path in deletionPaths)
        {
            rootKey.DeleteSubKey(path, throwOnMissingSubKey: false);
            using var verification = rootKey.OpenSubKey(path, writable: false);
            if (verification is not null)
            {
                throw new ProtectedRegistryMutationException(
                    PipeErrorCodes.RegistryMutationVerificationFailed,
                    $"The registry key still exists after deletion: {rootKey.Name}\\{path}.");
            }
        }

        void CollectDeletionPaths(string path)
        {
            using var key = rootKey.OpenSubKey(path, RegistryKeyPermissionCheck.ReadSubTree,
                RegistryRights.ReadKey | RegistryRights.Delete);
            if (key is null)
            {
                return;
            }

            foreach (var child in key.GetSubKeyNames())
            {
                CollectDeletionPaths($@"{path}\{child}");
            }

            deletionPaths.Add(path);
        }
    }

    private static bool TrySplitAbsoluteRegistryPath(string absoluteRegistryPath, out RegistryKey rootKey, out string subPath)
    {
        rootKey = null!;
        subPath = string.Empty;

        if (string.IsNullOrWhiteSpace(absoluteRegistryPath))
        {
            return false;
        }

        var normalized = absoluteRegistryPath.Trim();
        foreach (var pair in new (string Prefix, RegistryKey Key)[]
                 {
                     (@"HKEY_LOCAL_MACHINE\", Registry.LocalMachine),
                     (@"HKLM\", Registry.LocalMachine),
                     (@"HKEY_USERS\", Registry.Users),
                     (@"HKU\", Registry.Users),
                     (@"HKEY_CLASSES_ROOT\", Registry.ClassesRoot),
                     (@"HKCR\", Registry.ClassesRoot)
                 })
        {
            if (!normalized.StartsWith(pair.Prefix, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            rootKey = pair.Key;
            subPath = normalized[pair.Prefix.Length..];
            return true;
        }

        return false;
    }

    private sealed record RegistryRootDescriptor(
        ContextMenuCategory Category,
        string RelativePath,
        ContextMenuEntryKind EntryKind,
        string? StableRelativePath = null,
        bool IsDisabledContainer = false,
        RegistryRootInstanceScope InstanceScope = RegistryRootInstanceScope.AllKnownInstances,
        string? DiagnosticSource = null)
    {
        /// <summary>
        /// Gets the stable Relative Path.
        /// </summary>
        public string StableRelativePath { get; } = StableRelativePath ?? RelativePath;
    }

    internal sealed record AssociatedClassRoot(string ClassRoot, IReadOnlyList<AssociatedClassRootSource> Sources)
    {
        public string SourcesText => string.Join("|", Sources);
    }

    internal enum AssociatedClassRootSource
    {
        SystemFileAssociations,
        ExtensionKey,
        DefaultProgIdUser,
        DefaultProgIdMachine,
        ExtensionOpenWithProgidsUser,
        ExtensionOpenWithProgidsMachine,
        FileExtsUserChoice,
        FileExtsOpenWithProgids
    }

    private enum RegistryRootInstanceScope
    {
        AllKnownInstances,
        MachineAndFrontendUser
    }

    private sealed class AssociatedClassRootBuilder
    {
        private readonly List<AssociatedClassRootSource> _sources = [];

        public AssociatedClassRootBuilder(string classRoot)
        {
            ClassRoot = classRoot;
        }

        public string ClassRoot { get; }

        public void AddSource(AssociatedClassRootSource source)
        {
            if (!_sources.Contains(source))
            {
                _sources.Add(source);
            }
        }

        public AssociatedClassRoot ToAssociatedClassRoot()
            => new(ClassRoot, _sources.ToArray());
    }

    private sealed record RegistryRootInstance(
        RegistryKey Hive,
        string ClassesBasePath,
        string AbsoluteRootPath)
    {
        /// <summary>
        /// Opens base Key.
        /// </summary>
        public RegistryKey? OpenBaseKey(string relativePath) => Hive.OpenSubKey($@"{ClassesBasePath}\{relativePath}", writable: false);

        /// <summary>
        /// Executes compose Absolute Path.
        /// </summary>
        public string ComposeAbsolutePath(string relativePath) => $@"{AbsoluteRootPath}\{relativePath}";
    }

    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_READ = 0x0008;
    private const int ERROR_NOT_ALL_ASSIGNED = 1300;
    private const string SE_BACKUP_NAME = "SeBackupPrivilege";

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LUID_AND_ATTRIBUTES
    {
        public LUID Luid;
        public uint Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 1)]
        public LUID_AND_ATTRIBUTES[] Privileges;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool LookupPrivilegeValue(string? systemName, string privilegeName, out LUID lpLuid);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Auto)]
    private static extern bool AdjustTokenPrivileges(IntPtr tokenHandle, bool disableAllPrivileges, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, ref uint returnLength);

    [DllImport("advapi32.dll", EntryPoint = "RegQueryInfoKeyW", CharSet = CharSet.Unicode)]
    private static extern int RegQueryInfoKey(
        IntPtr key,
        StringBuilder? keyClass,
        IntPtr keyClassLength,
        IntPtr reserved,
        IntPtr subKeyCount,
        IntPtr maxSubKeyNameLength,
        IntPtr maxClassLength,
        IntPtr valueCount,
        IntPtr maxValueNameLength,
        IntPtr maxValueLength,
        IntPtr securityDescriptorLength,
        out long lastWriteFileTime);

    private static bool EnableBackupPrivilege()
    {
        try
        {
            IntPtr tokenHandle;
            var processHandle = System.Diagnostics.Process.GetCurrentProcess().SafeHandle;
            if (!OpenProcessToken(processHandle.DangerousGetHandle(), TOKEN_ADJUST_PRIVILEGES | TOKEN_READ, out tokenHandle))
            {
                return false;
            }

            try
            {
                var privilege = new LUID_AND_ATTRIBUTES
                {
                    Luid = new LUID(),
                    Attributes = SE_PRIVILEGE_ENABLED
                };

                if (!LookupPrivilegeValue(null, SE_BACKUP_NAME, out privilege.Luid))
                {
                    return false;
                }

                var privileges = new TOKEN_PRIVILEGES
                {
                    PrivilegeCount = 1,
                    Privileges = [privilege]
                };

                var length = 0u;
                if (!AdjustTokenPrivileges(tokenHandle, false, ref privileges, 0u, IntPtr.Zero, ref length))
                {
                    return false;
                }

                return Marshal.GetLastWin32Error() != ERROR_NOT_ALL_ASSIGNED;
            }
            finally
            {
                CloseHandle(tokenHandle);
            }
        }
        catch
        {
            return false;
        }
    }

    private static void DeleteRegistrySubKeyTreeWithFallback(string fullPath)
    {
        if (string.IsNullOrWhiteSpace(fullPath))
        {
            return;
        }

        EnableBackupPrivilege();

        try
        {
            DeleteRegistryKeyTree(fullPath);
            return;
        }
        catch (UnauthorizedAccessException)
        {
        }

        if (TrySplitAbsoluteRegistryPath(fullPath, out var rootKey, out var subPath))
        {
            var parentPath = subPath.Contains('\\') ? subPath[..subPath.LastIndexOf('\\')] : string.Empty;
            var keyName = subPath.Contains('\\') ? subPath[(subPath.LastIndexOf('\\') + 1)..] : subPath;

            if (rootKey == Registry.ClassesRoot)
            {
                var machineRoot = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Classes", writable: true);
                if (machineRoot is not null)
                {
                    using var parent = machineRoot.OpenSubKey(parentPath, writable: true);
                    parent?.DeleteSubKeyTree(keyName, throwOnMissingSubKey: false);
                    return;
                }
            }
        }
    }
}

internal static class ShellChangeNotifier
{
    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0x0000;

    public static void NotifyAssociationsChanged()
    {
        SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}

/// <summary>
/// Represents the result of a disabled-state reconciliation pass.
/// </summary>
public sealed record DisabledStateReconciliationResult(
    bool HasChanges,
    IReadOnlyList<string> ReconciledItemIds,
    IReadOnlyList<string> FailedItemIds);
