using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace ContextMenuMgr.Contracts;

public enum PortableServiceRegistrationState { Absent, Owned, PendingDeletion, Foreign, Uncertain }
public enum PortableServiceStatus { Absent, Stopped, StartPending, StopPending, Running, ContinuePending, PausePending, Paused }
public sealed class PortableServiceConflictException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

public static class PortableServiceStartup
{
    public static PortableServiceStatus GetCurrentStatus()
    {
        var scm = OpenSCManager(null, null, 1);
        if (scm == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error());
        try
        {
            var service = OpenService(scm, ServiceMetadata.ServiceName, 4);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == 1060) return PortableServiceStatus.Absent;
                throw new Win32Exception(error);
            }
            try
            {
                if (!QueryServiceStatus(service, out var status)) throw new Win32Exception(Marshal.GetLastWin32Error());
                return status.State is >= 1 and <= 7
                    ? (PortableServiceStatus)status.State
                    : throw new InvalidOperationException($"Unexpected Windows Service status {status.State}.");
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static void EnsureStoppedForPortable()
    {
        PortableServiceStatus status;
        try { status = GetCurrentStatus(); }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            throw new PortableServiceConflictException($"Could not verify that Context Menu Manager Plus Service is stopped. {ex.Message}", ex);
        }
        if (status is not (PortableServiceStatus.Absent or PortableServiceStatus.Stopped))
            throw new PortableServiceConflictException($"Context Menu Manager Plus Service is {status}. Close or stop the competing runtime before changing menus or Portable Data.");
    }

    // Read-only, fixed-service inspection. Each observation closes its SCM
    // handles, so observing pending deletion cannot itself prolong deletion.
    public static PortableServiceRegistrationState Observe(string expectedExecutable)
    {
        var scm = OpenSCManager(null, null, 1);
        if (scm == IntPtr.Zero) return PortableServiceRegistrationState.Uncertain;
        try
        {
            var service = OpenService(scm, ServiceMetadata.ServiceName, 5);
            if (service == IntPtr.Zero) return Marshal.GetLastWin32Error() switch
            {
                1060 => PortableServiceRegistrationState.Absent,
                1072 => PortableServiceRegistrationState.PendingDeletion,
                _ => PortableServiceRegistrationState.Uncertain
            };
            try
            {
                const int bufferSize = 8192;
                var buffer = Marshal.AllocHGlobal(bufferSize);
                try
                {
                    if (!QueryServiceConfig(service, buffer, bufferSize, out _)) return PortableServiceRegistrationState.Uncertain;
                    var config = Marshal.PtrToStructure<ServiceConfig>(buffer);
                    if (!string.Equals(Marshal.PtrToStringUni(config.BinaryPath)?.Trim(),
                        $"\"{Path.GetFullPath(expectedExecutable)}\" --service", StringComparison.OrdinalIgnoreCase))
                        return PortableServiceRegistrationState.Foreign;
                    if (!QueryServiceStatus(service, out var status)) return PortableServiceRegistrationState.Uncertain;
                    return status.State == 3 ? PortableServiceRegistrationState.PendingDeletion : PortableServiceRegistrationState.Owned;
                }
                finally { Marshal.FreeHGlobal(buffer); }
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static async Task<PortableServiceRegistrationState> WaitForSettledAsync(
        Func<PortableServiceRegistrationState> observe, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var state = observe();
            if (state != PortableServiceRegistrationState.PendingDeletion || clock.Elapsed >= timeout) return state;
            await Task.Delay(TimeSpan.FromMilliseconds(Math.Clamp((timeout - clock.Elapsed).TotalMilliseconds, 1, 200)), cancellationToken).ConfigureAwait(false);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceConfig
    {
        public uint Type, Start, Error;
        public IntPtr BinaryPath, Group;
        public uint Tag;
        public IntPtr Dependencies, Account, DisplayName;
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus { public uint Type, State, Controls, ExitCode, ServiceExitCode, Checkpoint, WaitHint; }
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool QueryServiceConfig(IntPtr service, IntPtr buffer, int size, out int needed);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
