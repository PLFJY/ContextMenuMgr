using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>Owns the verified desktop identity token; execution capabilities have independent lifetimes.</summary>
#if CONTEXTMENUMGR_PORTABLE_SINGLE_FILE
internal sealed class DesktopUserIdentity : IDisposable, IInteractiveFileOperationIdentity
#else
internal sealed class DesktopUserIdentity : IDisposable
#endif
{
    private const uint TokenDuplicate = 0x0002;
    private const uint TokenImpersonate = 0x0004;
    private const uint TokenQuery = 0x0008;
    private const uint ProcessQueryLimitedInformation = 0x1000;
    private const int ErrorInsufficientBuffer = 122;
    private const int KeyRead = 0x20019;
    private const int KeyWow64_64Key = 0x0100;
    private const int KeyWow64_32Key = 0x0200;
    private const uint KnownFolderDontVerify = 0x00004000;
    private const int WindowsPathCapacity = 32768;

    private static readonly SecurityIdentifier InteractiveGroup = new(WellKnownSidType.InteractiveSid, null);
    private static readonly Guid LocalAppDataFolder = new("F1B32785-6FBA-4FCF-9D55-7B8E7F157091");
    private static readonly Guid RoamingAppDataFolder = new("3EB685DB-65F9-4CF6-A03A-E3EF65729F3D");

    private readonly SafeAccessTokenHandle _token;

    private DesktopUserIdentity(SafeAccessTokenHandle token, BackendUserContext context)
    {
        _token = token;
        Context = context;
    }

    public BackendUserContext Context { get; }

    public T RunAsInteractiveUser<T>(Func<T> action)
    {
        if (TryGetContext() is null)
            throw new InvalidOperationException("The verified desktop user's profile is no longer available.");
        return WindowsIdentity.RunImpersonated(_token, action);
    }

    public static DesktopUserIdentity Resolve(bool requireElevation = true)
    {
        try { return ResolveCore(requireElevation); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException or IOException or IdentityNotMappedException or ArgumentException or NotSupportedException)
        { throw new DesktopIdentityException(ex); }
    }

    private static DesktopUserIdentity ResolveCore(bool requireElevation)
    {
        using var currentProcess = Process.GetCurrentProcess();
        using var processIdentity = WindowsIdentity.GetCurrent();
        if ((requireElevation && ReadTokenInt(processIdentity.AccessToken, TokenInformation.Elevation) == 0) || currentProcess.SessionId <= 0)
            throw new InvalidOperationException("Start Portable from an interactive Explorer desktop and approve its administrator prompt.");

        int sessionId = currentProcess.SessionId;
        var shellWindow = GetShellWindow();
        if (shellWindow == IntPtr.Zero || GetWindowThreadProcessId(shellWindow, out uint shellPid) == 0)
            throw new InvalidOperationException("Windows Explorer is unavailable on the current desktop. Start or restart Explorer and reopen Portable.");

        // The window and image establish which process supplies the token. The SID from
        // the session logon independently binds that token to the intended desktop user.
        string userName = ReadSessionUser(sessionId);
        var sessionSid = (SecurityIdentifier)new NTAccount(userName).Translate(typeof(SecurityIdentifier));
        using var shell = OpenProcess(ProcessQueryLimitedInformation, false, shellPid);
        if (shell.IsInvalid) throw LastError("Open the current desktop shell process");
        var image = new StringBuilder(WindowsPathCapacity);
        uint imageLength = (uint)image.Capacity;
        if (!QueryFullProcessImageName(shell, 0, image, ref imageLength)) throw LastError("Read the desktop shell executable path");
        var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
        if (!string.Equals(image.ToString(), explorer, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("This Portable build requires the Windows Explorer desktop shell in its own session.");

        if (!OpenProcessToken(shell, TokenDuplicate | TokenQuery, out var shellToken))
            throw LastError("Open the desktop shell access token");
        using (shellToken)
        {
            // Retain identity without requiring a launch-capable handle at startup.
            if (!DuplicateTokenEx(shellToken,
                    TokenDuplicate | TokenImpersonate | TokenQuery,
                    IntPtr.Zero, 2 /* SecurityImpersonation */, 1 /* TokenPrimary */, out var token))
                throw LastError("Retain the desktop user's token");
            try
            {
                using var identity = new WindowsIdentity(token.DangerousGetHandle());
                if (identity.User is not { } tokenSid || !sessionSid.Equals(tokenSid)
                    || !new WindowsPrincipal(identity).IsInRole(InteractiveGroup)
                    || ReadTokenInt(token, TokenInformation.SessionId) != sessionId)
                {
                    throw new InvalidOperationException("The desktop shell token does not match the interactive user and session.");
                }

                if (GetShellWindow() != shellWindow || GetWindowThreadProcessId(shellWindow, out uint confirmedPid) == 0 || confirmedPid != shellPid)
                    throw new InvalidOperationException("The desktop shell changed while validating its identity. Reopen Portable after Explorer has restarted.");

                if (!IsHiveLoaded(sessionSid.Value))
                    throw new InvalidOperationException("The desktop user's registry hive is unavailable. Sign in again before reopening Portable.");
                var profile = ReadProfile(token);
                if (!Directory.Exists(profile))
                    throw new InvalidOperationException("The desktop user's profile directory is unavailable.");

                var (local, roaming) = WindowsIdentity.RunImpersonated(token,
                    () => (ReadKnownFolder(token, LocalAppDataFolder), ReadKnownFolder(token, RoamingAppDataFolder)));
                return new DesktopUserIdentity(token, new BackendUserContext(sessionSid, userName, profile, local, roaming, sessionId));
            }
            catch
            {
                token.Dispose();
                throw;
            }
        }
    }

    public BackendUserContext? TryGetContext() =>
        !_token.IsClosed && IsHiveLoaded(Context.Sid) && Directory.Exists(Context.ProfilePath) ? Context : null;

    public RegistryKey OpenClassesRoot(RegistryView view)
    {
        if (TryGetContext() is null)
            throw new InvalidOperationException("The verified desktop user's profile is no longer available.");
        var desiredAccess = KeyRead | (view switch
        {
            RegistryView.Registry64 => KeyWow64_64Key,
            RegistryView.Registry32 => KeyWow64_32Key,
            _ => 0
        });
        int result = RegOpenUserClassesRoot(_token, 0, desiredAccess, out var handle);
        if (result != 0) throw new Win32Exception(result, "Open the desktop user's merged Classes registry view.");
        try
        {
            return RegistryKey.FromHandle(handle, view);
        }
        catch
        {
            handle.Dispose();
            throw;
        }
    }

    public RegistryKey OpenUserHive(RegistryView view = RegistryView.Default)
    {
        if (TryGetContext() is null)
            throw new InvalidOperationException("The verified desktop user's profile is no longer available.");
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, view);
        return users.OpenSubKey(Context.Sid, writable: false)
            ?? throw new InvalidOperationException("The verified desktop user's registry hive is no longer loaded.");
    }

    public bool TryOpenClassesRoot(BackendUserContext context, FileLogger logger,
        out IFrontendClassesRoot? root, out string? failure)
    {
        root = null;
        try
        {
            if (!Context.UserSid.Equals(context.UserSid) || Context.SessionId != context.SessionId)
                throw new InvalidOperationException("The requested SID and session do not match the verified desktop user.");
            var view = Environment.Is64BitOperatingSystem ? RegistryView.Registry64 : RegistryView.Default;
            root = new PortableClassesRoot(OpenClassesRoot(view));
            failure = null;
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or IOException)
        {
            failure = ex.Message;
            logger.LogFireAndForget(RuntimeLogLevel.Warning, $"ShellNewMergedClassesOpenFailed: Hosting=InProcess, Error={ex.Message}.");
            return false;
        }
    }

    public string ExpandEnvironmentVariables(string value)
    {
        if (!value.Contains('%')) return value;
        var expanded = new StringBuilder(WindowsPathCapacity);
        if (!ExpandEnvironmentStringsForUser(_token, value, expanded, (uint)expanded.Capacity))
            throw LastError("Expand the desktop user's environment variables");
        return expanded.ToString();
    }

    public string ResolveUserPath(string value)
    {
        var expanded = ExpandEnvironmentVariables(value);
        if (!Path.IsPathFullyQualified(expanded))
            throw new InvalidOperationException("A desktop-user data path must resolve to an absolute path.");
        return Path.GetFullPath(expanded);
    }

    // Identity access never implies authorization to execute third-party code.
    internal SafeAccessTokenHandle IdentityToken => _token;

    internal static void OpenDesktopTarget(string target)
    {
#if CONTEXTMENUMGR_IN_PROCESS
        InProcessBootstrap.User.StartDesktopProcess([target]).Dispose();
#else
        using var desktop = Resolve(requireElevation: false);
        desktop.StartDesktopProcess([target]).Dispose();
#endif
    }

    public Process StartDesktopProcess(IEnumerable<string> arguments)
        => StartIdentityProcess(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), arguments, Context.ProfilePath);

    public Process StartRegistryExport(string registryPath, string fileName)
        => StartIdentityProcess(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "reg.exe"),
            ["export", registryPath, fileName, "/y"], Context.ProfilePath);

    private static string RegistryEditorPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "regedit.exe");

    public Task StartRegistryEditorAsync(bool newInstance)
    {
        const int errorElevationRequired = 740;
        try
        {
            StartIdentityProcess(RegistryEditorPath, newInstance ? ["-m"] : [], Context.ProfilePath).Dispose();
            return Task.CompletedTask;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == errorElevationRequired)
        {
            FrontendDebugLog.Operation("FrontendOperation", "RegistryEditorElevationRequired: Win32Error=740.");
        }

        using var current = WindowsIdentity.GetCurrent();
        ExecutionToken.Validate(current.AccessToken, Context.UserSid, Context.SessionId!.Value, reduced: false);
#if !CONTEXTMENUMGR_IN_PROCESS
        if (ReadTokenInt(current.AccessToken, TokenInformation.Elevation) == 0)
            return RequestRegistryEditorElevationAsync(newInstance);
#endif
        StartElevatedRegistryEditor(current, newInstance);
        return Task.CompletedTask;
    }

    private void StartElevatedRegistryEditor(WindowsIdentity current, bool newInstance)
    {
        using var token = ExecutionToken.Duplicate(current.AccessToken);
        ExecutionToken.StartProcess(token, RegistryEditorPath, newInstance ? ["-m"] : [], Context.ProfilePath,
            Context.UserSid, Context.SessionId!.Value, reduced: false).Dispose();
    }

#if !CONTEXTMENUMGR_IN_PROCESS
    internal const string RegistryEditorSwitch = "--launch-registry-editor";

    private async Task RequestRegistryEditorElevationAsync(bool newInstance)
    {
        // UAC can accept another account. Verify the resulting identity before starting Regedit.
        var info = new ProcessStartInfo(Environment.ProcessPath ?? throw new InvalidOperationException("Frontend path unavailable."))
        {
            UseShellExecute = true,
            Verb = "runas",
            WorkingDirectory = AppContext.BaseDirectory,
            ArgumentList =
            {
                RegistryEditorSwitch, Context.Sid,
                Context.SessionId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture),
                newInstance ? "1" : "0"
            }
        };
        using var helper = Process.Start(info) ?? throw new InvalidOperationException("Failed to start the Registry Editor launcher.");
        await helper.WaitForExitAsync();
        if (helper.ExitCode != 0) throw new Win32Exception(helper.ExitCode);
    }

    internal static int LaunchRegistryEditor(string[] args)
    {
        const int accessDenied = 5;
        try
        {
            using var desktop = Resolve(requireElevation: true);
            if (args is not [RegistryEditorSwitch, var sid, var session, "0" or "1"]
                || sid != desktop.Context.Sid || session != desktop.Context.SessionId!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture))
                return accessDenied;
            using var current = WindowsIdentity.GetCurrent();
            desktop.StartElevatedRegistryEditor(current, args[3] == "1");
            return 0;
        }
        catch (Win32Exception ex) { return ex.NativeErrorCode; }
        catch (InvalidOperationException) { return accessDenied; }
        catch (UnauthorizedAccessException) { return accessDenied; }
    }
#endif

    private Process StartIdentityProcess(string executablePath, IEnumerable<string> arguments, string workingDirectory)
    {
        if (TryGetContext() is null)
            throw new InvalidOperationException("The verified desktop user's profile is no longer available.");
        using var launchToken = ExecutionToken.Duplicate(_token);
        return ExecutionToken.StartProcess(launchToken, executablePath, arguments, workingDirectory, Context.UserSid, Context.SessionId!.Value, reduced: false);
    }

    public Process StartIconCacheRefresh()
        => StartIdentityProcess(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "ie4uinit.exe"),
            ["-show"], Context.ProfilePath);

    public void CreatePrivateDirectory(string directory)
    {
        if (TryGetContext() is null)
            throw new InvalidOperationException("The verified desktop user's profile is no longer available.");
        var sddl = $"D:P(A;OICI;FA;;;{Context.Sid})(A;OICI;FA;;;SY)(A;OICI;FA;;;BA)S:(ML;OICI;NW;;;ME)";
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor(sddl, 1, out var descriptor, out _))
            throw LastError("Create the Deep Analysis directory access rules");
        try
        {
            var attributes = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), Descriptor = descriptor };
            if (!CreateDirectory(directory, ref attributes))
                throw LastError("Create the private Deep Analysis operation directory");
        }
        finally { LocalFree(descriptor); }
    }

    public void Dispose() => _token.Dispose();

    private static bool IsHiveLoaded(string sid)
    {
        using var users = RegistryKey.OpenBaseKey(RegistryHive.Users, RegistryView.Default);
        using var user = users.OpenSubKey(sid, writable: false);
        return user is not null;
    }

    private static string ReadSessionUser(int sessionId)
    {
        var account = ReadSessionText(sessionId, 5 /* WTSUserName */);
        var domain = ReadSessionText(sessionId, 7 /* WTSDomainName */);
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrWhiteSpace(domain))
            throw new InvalidOperationException("Windows could not identify the logged-on user for this session. Sign in again before reopening Portable.");
        return new NTAccount(domain, account).Value;
    }

    private static string ReadSessionText(int sessionId, int infoClass)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, sessionId, infoClass, out var buffer, out _))
            throw LastError("Read the logged-on user for the current Windows session");
        try { return Marshal.PtrToStringUni(buffer) ?? string.Empty; }
        finally { WTSFreeMemory(buffer); }
    }

    private static int ReadTokenInt(SafeAccessTokenHandle token, TokenInformation infoClass)
    {
        if (!GetTokenInformation(token, infoClass, out int value, sizeof(int), out _))
            throw LastError($"Read token {infoClass}");
        return value;
    }

    private static string ReadProfile(SafeAccessTokenHandle token)
    {
        uint size = 0;
        _ = GetUserProfileDirectory(token, null, ref size);
        if (Marshal.GetLastWin32Error() != ErrorInsufficientBuffer || size == 0 || size > WindowsPathCapacity)
            throw LastError("Determine the desktop user's profile path length");
        var profile = new StringBuilder((int)size);
        if (!GetUserProfileDirectory(token, profile, ref size)) throw LastError("Read the desktop user's profile path");
        return RequireFullPath(profile.ToString());
    }

    private static string ReadKnownFolder(SafeAccessTokenHandle token, Guid folder)
    {
        int result = SHGetKnownFolderPath(in folder, KnownFolderDontVerify, token, out var path);
        try
        {
            Marshal.ThrowExceptionForHR(result);
            return RequireFullPath(Marshal.PtrToStringUni(path));
        }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    private static string RequireFullPath(string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
        ? Path.GetFullPath(path)
        : throw new InvalidOperationException("Windows returned an invalid desktop-user profile or AppData path.");

    private static Win32Exception LastError(string action)
    {
        var error = new Win32Exception(Marshal.GetLastWin32Error());
        return new Win32Exception(error.NativeErrorCode, $"{action}. {error.Message}");
    }

    private sealed class PortableClassesRoot(RegistryKey classesRoot) : IFrontendClassesRoot
    {
        public RegistryKey ClassesRoot { get; } = classesRoot;

        public void Dispose() => ClassesRoot.Dispose();
    }

    private enum TokenInformation
    {
        SessionId = 12,
        Elevation = 20
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern IntPtr GetShellWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    private static extern SafeProcessHandle OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint processId);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(SafeProcessHandle process, uint flags, StringBuilder name, ref uint size);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, IntPtr attributes,
        int impersonationLevel, int tokenType, out SafeAccessTokenHandle duplicate);

    [StructLayout(LayoutKind.Sequential)]
    private struct SecurityAttributes
    {
        public int Length;
        public IntPtr Descriptor;
        public int InheritHandle;
    }

    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string descriptor, uint revision,
        out IntPtr securityDescriptor, out uint size);

    [DllImport("kernel32.dll", EntryPoint = "CreateDirectoryW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CreateDirectory(string path, ref SecurityAttributes attributes);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern IntPtr LocalFree(IntPtr memory);

    [DllImport("advapi32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(SafeAccessTokenHandle token, TokenInformation infoClass,
        out int data, int size, out int required);

    [DllImport("wtsapi32.dll", EntryPoint = "WTSQuerySessionInformationW", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int sessionId, int infoClass, out IntPtr buffer, out int bytes);

    [DllImport("wtsapi32.dll", ExactSpelling = true)]
    private static extern void WTSFreeMemory(IntPtr memory);

    [DllImport("userenv.dll", EntryPoint = "GetUserProfileDirectoryW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetUserProfileDirectory(SafeAccessTokenHandle token, StringBuilder? path, ref uint size);

    [DllImport("shell32.dll", ExactSpelling = true)]
    private static extern int SHGetKnownFolderPath(in Guid folder, uint flags, SafeAccessTokenHandle token, out IntPtr path);

    [DllImport("advapi32.dll", ExactSpelling = true)]
    private static extern int RegOpenUserClassesRoot(SafeAccessTokenHandle token, int options, int access, out SafeRegistryHandle key);

    [DllImport("userenv.dll", EntryPoint = "ExpandEnvironmentStringsForUserW", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ExpandEnvironmentStringsForUser(SafeAccessTokenHandle token, string source, StringBuilder destination, uint size);
}

internal sealed class DesktopIdentityException(Exception inner) : InvalidOperationException("Desktop identity verification failed.", inner);

internal sealed class PortableDataValidationException(Exception inner) : InvalidOperationException("Portable Data validation failed.", inner);
