using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace ContextMenuMgr.Frontend.Services;

/// <summary>A short-lived execution capability, separate from desktop identity. Not a sandbox.</summary>
internal sealed class ExecutionToken : IDisposable
{
    private const uint TokenAccess = 0x18f; // assign, duplicate, impersonate, query, adjust default/session
    private readonly SafeAccessTokenHandle _token;
    private readonly SecurityIdentifier _sid;
    private readonly int _session;
    internal string Source { get; }

    private ExecutionToken(SafeAccessTokenHandle token, SecurityIdentifier sid, int session, string source)
        => (_token, _sid, _session, Source) = (token, sid, session, source);

    internal static ExecutionToken Acquire(DesktopUserIdentity user)
    {
        var context = user.TryGetContext() ?? throw new ExecutionIsolationException("InteractiveUserUnavailable");
        using var original = Duplicate(user.IdentityToken);
        var sid = context.UserSid;
        var session = context.SessionId!.Value;
        if (IsSuitable(original, sid, session))
            return new(Duplicate(original), sid, session, "Desktop");

        // Absence of a linked token is normal when UAC/AAM is disabled.
        using (var linked = TryGetLinkedToken(original))
        {
            if (linked is not null && IsSuitable(linked, sid, session))
                return new(Duplicate(linked), sid, session, "Linked");
        }
        try
        {
            var restricted = Restrict(original, sid);
            try
            {
                Validate(restricted, sid, session, reduced: true);
                return new(restricted, sid, session, "Restricted");
            }
            catch { restricted.Dispose(); throw; }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            throw new ExecutionIsolationException("ExecutionTokenUnavailable", ex);
        }
    }

    internal Process Start(ProcessStartInfo info)
    {
        ObjectDisposedException.ThrowIf(_token.IsClosed, this);
        // This native launch owns no managed standard streams. Reflect the actual
        // transport in the launch descriptor; attached Process.StartInfo is unavailable.
        info.RedirectStandardInput = false;
        info.RedirectStandardOutput = false;
        info.RedirectStandardError = false;
        FrontendDebugLog.Info("ProbeHostToken", $"Source={Source}, SID={_sid.Value}, Session={_session}.");
        return StartProcess(_token, info.FileName, info.ArgumentList, info.WorkingDirectory, _sid, _session, reduced: true);
    }

    internal static SafeAccessTokenHandle Duplicate(SafeAccessTokenHandle token)
    {
        if (!DuplicateTokenEx(token, TokenAccess, IntPtr.Zero, 2, 1, out var copy)) throw Error("DuplicateTokenEx");
        return copy;
    }

    private static SafeAccessTokenHandle? TryGetLinkedToken(SafeAccessTokenHandle token)
    {
        using var data = Read(token, 19, optional: true);
        return data.Pointer == IntPtr.Zero ? null : new SafeAccessTokenHandle(Marshal.ReadIntPtr(data.Pointer));
    }

    private static bool IsSuitable(SafeAccessTokenHandle token, SecurityIdentifier sid, int session)
    {
        try { Validate(token, sid, session, reduced: true); return true; }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or System.Security.SecurityException) { return false; }
    }

    internal static void Validate(SafeAccessTokenHandle token, SecurityIdentifier sid, int session, bool reduced)
    {
        using var identity = new WindowsIdentity(token.DangerousGetHandle());
        if (identity.User is null || !sid.Equals(identity.User) || ReadInt(token, 12) != session
            || !new WindowsPrincipal(identity).IsInRole(new SecurityIdentifier(WellKnownSidType.InteractiveSid, null)))
            throw new InvalidOperationException("Execution token SID, session or interactive logon context mismatch.");
        if (!reduced) return;
        using var owner = Read(token, 4);
        if (!sid.Equals(new SecurityIdentifier(Marshal.ReadIntPtr(owner.Pointer))))
            throw new InvalidOperationException("Execution token retains a privileged or unrelated default owner.");
        using var integrity = Read(token, 25);
        var label = new SecurityIdentifier(Marshal.ReadIntPtr(integrity.Pointer));
        if (label.Value != "S-1-16-8192" || ReadInt(token, 26) != 0
            || new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator))
            throw new InvalidOperationException("Execution token has unsafe integrity, UIAccess or effective administrator membership.");
        // Check enabled groups, not TokenElevation: artificial restrictions need not change that field.
        foreach (var group in Groups(token))
            if ((group.Attributes & 4) != 0 && !AllowedGroup(group.Sid, group.Attributes))
                throw new InvalidOperationException($"Execution token retains privileged/unknown group {group.Sid}.");
        foreach (var privilege in Privileges(token))
            if (!AllowedPrivilege(privilege.Luid))
                throw new InvalidOperationException($"Execution token retains privilege {PrivilegeName(privilege.Luid)}.");
    }

    private static bool AllowedGroup(SecurityIdentifier sid, uint attributes)
        => (attributes & 0xc0000000) == 0xc0000000 // per-logon SID
        || sid.Value is "S-1-1-0" or "S-1-2-0" or "S-1-2-1" or "S-1-5-4" or "S-1-5-11" or "S-1-5-15" or "S-1-5-32-545" or "S-1-5-113" or "S-1-5-64-10" or "S-1-5-64-14" or "S-1-5-64-21"
        || (sid.Value.StartsWith("S-1-5-21-", StringComparison.Ordinal) && sid.Value.EndsWith("-513", StringComparison.Ordinal)) // Domain Users
        || sid.Value.StartsWith("S-1-16-", StringComparison.Ordinal)
        || sid.Value.StartsWith("S-1-5-5-", StringComparison.Ordinal);

    private static bool AllowedPrivilege(Luid luid) => PrivilegeName(luid) is
        "SeChangeNotifyPrivilege" or "SeShutdownPrivilege" or "SeUndockPrivilege" or "SeIncreaseWorkingSetPrivilege" or "SeTimeZonePrivilege";

    private static SafeAccessTokenHandle Restrict(SafeAccessTokenHandle original, SecurityIdentifier user)
    {
        var groups = Groups(original).Where(g => !AllowedGroup(g.Sid, g.Attributes)).ToArray();
        var privileges = Privileges(original).Where(p => PrivilegeName(p.Luid) != "SeChangeNotifyPrivilege").ToArray();
        var allocations = new List<IntPtr>();
        SafeAccessTokenHandle? result = null;
        try
        {
            var disabled = groups.Select(g => new SidAndAttributes { Sid = AllocateSid(g.Sid, allocations) }).ToArray();
            // No restricting SID list: use deny-only groups and privilege deletion. A same-user
            // owned object can still be accessible. This is privilege reduction, not a sandbox.
            if (!CreateRestrictedToken(original, 0, (uint)disabled.Length, disabled,
                    (uint)privileges.Length, privileges, 0, IntPtr.Zero, out result)) throw Error("CreateRestrictedToken");
            var medium = AllocateSid(new SecurityIdentifier("S-1-16-8192"), allocations);
            var label = new SidAndAttributes { Sid = medium, Attributes = 0x20 };
            using var labelBuffer = new NativeBuffer(Marshal.SizeOf<SidAndAttributes>() + 12);
            Marshal.StructureToPtr(label, labelBuffer.Pointer, false);
            if (!SetTokenInformation(result, 25, labelBuffer.Pointer, Marshal.SizeOf<SidAndAttributes>() + 12)) throw Error("Set token integrity");
            using var uiAccess = new NativeBuffer(sizeof(int));
            Marshal.WriteInt32(uiAccess.Pointer, 0);
            if (!SetTokenInformation(result, 26, uiAccess.Pointer, sizeof(int))) throw Error("Clear token UIAccess");
            // Administrators must not remain the default owner or primary group.
            var owner = new SidAndAttributes { Sid = AllocateSid(user, allocations) };
            if (!SetTokenInformation(result, 4, ref owner, IntPtr.Size)) throw Error("Set token owner");
            var primary = new SidAndAttributes { Sid = AllocateSid(new SecurityIdentifier("S-1-5-32-545"), allocations) };
            if (!SetTokenInformation(result, 5, ref primary, IntPtr.Size)) throw Error("Set token primary group");
            ConfigureChildObjectAccess(result, user);
            return result;
        }
        catch { result?.Dispose(); throw; }
        finally { foreach (var allocation in allocations) Marshal.FreeHGlobal(allocation); }
    }

    private static void ConfigureChildObjectAccess(SafeAccessTokenHandle token, SecurityIdentifier user)
    {
        // Explicit object grants allow the intended user, SYSTEM and the elevated parent to supervise the child.
        if (!ConvertStringSecurityDescriptorToSecurityDescriptor($"D:(A;;GA;;;{user.Value})(A;;GA;;;SY)(A;;GA;;;BA)", 1, out var sd, out _)) throw Error("Token default DACL");
        try
        {
            if (!GetSecurityDescriptorDacl(sd, out _, out var acl, out _)) throw Error("Read token default DACL");
            var dacl = new SidAndAttributes { Sid = acl };
            if (!SetTokenInformation(token, 6, ref dacl, IntPtr.Size)) throw Error("Set token default DACL");
        }
        finally { LocalFree(sd); }
    }

    private static IntPtr AllocateSid(SecurityIdentifier sid, List<IntPtr> allocations)
    {
        var bytes = new byte[sid.BinaryLength]; sid.GetBinaryForm(bytes, 0);
        var pointer = Marshal.AllocHGlobal(bytes.Length); allocations.Add(pointer);
        Marshal.Copy(bytes, 0, pointer, bytes.Length); return pointer;
    }

    private static (SecurityIdentifier Sid, uint Attributes)[] Groups(SafeAccessTokenHandle token)
    {
        using var data = Read(token, 2);
        int count = Marshal.ReadInt32(data.Pointer);
        var groups = new (SecurityIdentifier, uint)[count];
        int offset = Marshal.OffsetOf<TokenGroups>(nameof(TokenGroups.First)).ToInt32();
        for (int i = 0; i < count; i++)
        {
            var group = Marshal.PtrToStructure<SidAndAttributes>(data.Pointer + offset + i * Marshal.SizeOf<SidAndAttributes>());
            groups[i] = (new SecurityIdentifier(group.Sid), group.Attributes);
        }
        return groups;
    }

    private static LuidAndAttributes[] Privileges(SafeAccessTokenHandle token)
    {
        using var data = Read(token, 3);
        int count = Marshal.ReadInt32(data.Pointer);
        var values = new LuidAndAttributes[count];
        for (int i = 0; i < count; i++) values[i] = Marshal.PtrToStructure<LuidAndAttributes>(data.Pointer + 4 + i * Marshal.SizeOf<LuidAndAttributes>());
        return values;
    }

    private static string PrivilegeName(Luid luid)
    {
        int length = 256; var name = new StringBuilder(length);
        if (!LookupPrivilegeName(null, ref luid, name, ref length)) throw Error("LookupPrivilegeName");
        return name.ToString();
    }

    private static int ReadInt(SafeAccessTokenHandle token, int kind) { using var data = Read(token, kind); return Marshal.ReadInt32(data.Pointer); }
    private static NativeBuffer Read(SafeAccessTokenHandle token, int kind, bool optional = false)
    {
        _ = GetTokenInformation(token, kind, IntPtr.Zero, 0, out int size);
        if (size <= 0) { if (optional) return new(0); throw Error($"TokenInformation({kind})"); }
        var data = new NativeBuffer(size);
        if (GetTokenInformation(token, kind, data.Pointer, size, out _)) return data;
        data.Dispose(); if (optional) return new(0); throw Error($"TokenInformation({kind})");
    }

    internal static Process StartProcess(SafeAccessTokenHandle token, string executable, IEnumerable<string> arguments,
        string directory, SecurityIdentifier sid, int session, bool reduced)
    {
        Validate(token, sid, session, reduced);
        // Callers pass owned launch copies, never the retained identity handle.
        ConfigureChildObjectAccess(token, sid);
        using var caller = Process.GetCurrentProcess();
        if (caller.SessionId != session) throw new InvalidOperationException("Launch session mismatch.");
        var line = new StringBuilder(QuoteArgument(executable));
        foreach (var argument in arguments) line.Append(' ').Append(QuoteArgument(argument));
        var startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfo>() };
        if (!CreateEnvironmentBlock(out var environment, token, false)) throw Error("CreateEnvironmentBlock");
        ProcessInformation child = default;
        try
        {
            // Start suspended: no handler code runs until the *actual* child token passes.
            bool started;
            using var current = WindowsIdentity.GetCurrent();
            if (!new WindowsPrincipal(current).IsInRole(WindowsBuiltInRole.Administrator) && current.User is not null && sid.Equals(current.User))
            {
                Validate(current.AccessToken, sid, session, reduced: false);
                if (!reduced || IsSuitable(current.AccessToken, sid, session))
                {
                    // A validated native caller needs no token-assignment privileges.
                    started = CreateProcess(executable, line, IntPtr.Zero, IntPtr.Zero, false, 0x08000404,
                        environment, directory, ref startup, out child);
                }
                else
                {
                    // An ordinary user cannot assign an arbitrary Explorer-derived token.
                    // The documented caller-token restriction exception applies to this copy.
                    using var restrictedCaller = Restrict(current.AccessToken, sid);
                    Validate(restrictedCaller, sid, session, reduced: true);
                    FrontendDebugLog.Info("ProbeHostToken", "LaunchToken=RestrictedCaller; independently verified same SID/session.");
                    started = CreateProcessAsUser(restrictedCaller, executable, line, IntPtr.Zero, IntPtr.Zero, false,
                        0x08000404, environment, directory, ref startup, out child);
                }
            }
            else
                started = CreateProcessWithToken(token, 0, executable, line, 0x08000404, environment, directory, ref startup, out child);
            if (!started) throw Error("Create suspended user process");
            using var handle = new SafeProcessHandle(child.Process, ownsHandle: false);
            if (!OpenProcessToken(handle, 0x0a, out var actual)) throw Error("Open child token");
            using (actual)
            {
                Validate(actual, sid, session, reduced);
                if (reduced)
                    FrontendDebugLog.Info("ProbeHostToken", $"ActualChildValidated: PID={child.ProcessId}, SID={sid.Value}, Session={session}, Integrity=Medium, UIAccess=0, Administrators=false, Elevation={ReadInt(actual, 20)}, Privileges={string.Join(",", Privileges(actual).Select(p => PrivilegeName(p.Luid)))}.");
            }
            var process = Process.GetProcessById(checked((int)child.ProcessId));
            try
            {
                // Pin the managed handle while the child is still suspended. A fast exit must
                // not lose exit-code/read-back or accidentally reopen a reused PID later.
                _ = process.SafeHandle;
                if (ResumeThread(child.Thread) == uint.MaxValue) throw Error("Resume validated child");
                return process;
            }
            catch { process.Dispose(); throw; }
        }
        catch
        {
            if (child.Process != IntPtr.Zero && !TerminateProcess(child.Process, 1))
                Trace.TraceError("Unable to terminate invalid suspended child PID={0}, error={1}", child.ProcessId, Marshal.GetLastWin32Error());
            throw;
        }
        finally
        {
            if (child.Thread != IntPtr.Zero) CloseHandle(child.Thread);
            if (child.Process != IntPtr.Zero) CloseHandle(child.Process);
            DestroyEnvironmentBlock(environment);
        }
    }

    internal static string QuoteArgument(string value)
    {
        var result = new StringBuilder("\""); int slashes = 0;
        foreach (var character in value)
        {
            if (character == '\\') { slashes++; continue; }
            if (character == '"') result.Append('\\', slashes * 2 + 1).Append(character);
            else result.Append('\\', slashes).Append(character);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('"').ToString();
    }

    public void Dispose() => _token.Dispose();
    private static Win32Exception Error(string action) => new(Marshal.GetLastWin32Error(), action);
    private sealed class NativeBuffer(int size) : IDisposable
    {
        internal IntPtr Pointer { get; } = size == 0 ? IntPtr.Zero : Marshal.AllocHGlobal(size);
        public void Dispose() { if (Pointer != IntPtr.Zero) Marshal.FreeHGlobal(Pointer); }
    }
    [StructLayout(LayoutKind.Sequential)] private struct SidAndAttributes { public IntPtr Sid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential)] private struct TokenGroups { public uint Count; public SidAndAttributes First; }
    [StructLayout(LayoutKind.Sequential)] private struct Luid { public uint Low; public int High; }
    [StructLayout(LayoutKind.Sequential)] private struct LuidAndAttributes { public Luid Luid; public uint Attributes; }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title;
        public int X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public short ShowWindow, Reserved2Size; public IntPtr Reserved2, StandardInput, StandardOutput, StandardError;
    }
    [StructLayout(LayoutKind.Sequential)] private struct ProcessInformation { public IntPtr Process, Thread; public uint ProcessId, ThreadId; }
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool DuplicateTokenEx(SafeAccessTokenHandle token, uint access, IntPtr attributes, int level, int type, out SafeAccessTokenHandle result);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetTokenInformation(SafeAccessTokenHandle token, int kind, IntPtr buffer, int size, out int required);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool CreateRestrictedToken(SafeAccessTokenHandle token, uint flags, uint disableCount, [In] SidAndAttributes[] disable, uint deleteCount, [In] LuidAndAttributes[] delete, uint restrictCount, IntPtr restrict, out SafeAccessTokenHandle result);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int kind, ref SidAndAttributes data, int size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool SetTokenInformation(SafeAccessTokenHandle token, int kind, IntPtr data, int size);
    [DllImport("advapi32.dll", EntryPoint = "LookupPrivilegeNameW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool LookupPrivilegeName(string? system, ref Luid luid, StringBuilder name, ref int length);
    [DllImport("advapi32.dll", EntryPoint = "ConvertStringSecurityDescriptorToSecurityDescriptorW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptor(string sddl, uint revision, out IntPtr sd, out uint size);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool GetSecurityDescriptorDacl(IntPtr sd, out bool present, out IntPtr acl, out bool defaulted);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr memory);
    [DllImport("userenv.dll", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out IntPtr environment, SafeAccessTokenHandle token, bool inherit);
    [DllImport("userenv.dll")] private static extern bool DestroyEnvironmentBlock(IntPtr environment);
    [DllImport("advapi32.dll", EntryPoint = "CreateProcessWithTokenW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessWithToken(SafeAccessTokenHandle token, uint flags, string executable, StringBuilder command, uint creationFlags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation process);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcess(string executable, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation process);
    [DllImport("advapi32.dll", EntryPoint = "CreateProcessAsUserW", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessAsUser(SafeAccessTokenHandle token, string executable, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, uint flags, IntPtr environment, string directory, ref StartupInfo startup, out ProcessInformation process);
    [DllImport("advapi32.dll", SetLastError = true)] private static extern bool OpenProcessToken(SafeProcessHandle process, uint access, out SafeAccessTokenHandle token);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern uint ResumeThread(IntPtr thread);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, uint code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}

internal sealed class ExecutionIsolationException(string code, Exception? inner = null) : InvalidOperationException(code, inner)
{
    internal string Code { get; } = code;
}
