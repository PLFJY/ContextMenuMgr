using System.Diagnostics;
using System.Reflection;
using System.Security.Principal;
using System.Security.AccessControl;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Frontend.Services;
using Microsoft.Win32.SafeHandles;
using Xunit;

namespace ContextMenuMgr.Tests;

// Exercise real Windows tokens. These checks do not establish UAC-disabled/AAM/COM compatibility.
public sealed class ExecutionTokenTests
{
    [Fact]
    public void ActualTokenRejectsDifferentUserAndSession()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        Assert.Throws<InvalidOperationException>(() => ExecutionToken.Validate(identity.AccessToken,
            new SecurityIdentifier("S-1-5-21-1-2-3-1001"), process.SessionId, reduced: false));
        Assert.Throws<InvalidOperationException>(() => ExecutionToken.Validate(identity.AccessToken,
            identity.User!, process.SessionId + 1, reduced: false));
    }

    [InteractiveTokenFact]
    public async Task RestrictedTokenRetainsIdentityAndLaunchesValidatedChild()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var current = Process.GetCurrentProcess();
        // Test the real restriction implementation without changing UAC or requiring elevation.
        var method = typeof(ExecutionToken).GetMethod("Restrict", BindingFlags.Static | BindingFlags.NonPublic)!;
        using var restricted = (SafeAccessTokenHandle)method.Invoke(null, [identity.AccessToken, identity.User!])!;
        ExecutionToken.Validate(restricted, identity.User!, current.SessionId, reduced: true);
        var path = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-TokenAcl-" + Guid.NewGuid().ToString("N"));
        File.WriteAllText(path, "admin-only access check");
        var file = new FileInfo(path);
        var originalAcl = file.GetAccessControl();
        try
        {
            var adminOnly = new FileSecurity();
            adminOnly.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
            adminOnly.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                FileSystemRights.FullControl, AccessControlType.Allow));
            file.SetAccessControl(adminOnly);
            Assert.Throws<UnauthorizedAccessException>(() => WindowsIdentity.RunImpersonated(restricted, () => File.ReadAllText(path)));
        }
        finally { file.SetAccessControl(originalAcl); File.Delete(path); }

        var context = new BackendUserContext(identity.User!, Environment.UserName,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), current.SessionId);
        using var desktop = (DesktopUserIdentity)Activator.CreateInstance(typeof(DesktopUserIdentity),
            BindingFlags.NonPublic | BindingFlags.Instance, null, [ExecutionToken.Duplicate(restricted), context], null)!;
        using var execution = ExecutionToken.Acquire(desktop);
        Assert.Equal("Desktop", execution.Source); // An already-safe token needs no additional reduction.
        var start = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "rundll32.exe"))
        { WorkingDirectory = context.ProfilePath };
        using var child = execution.Start(start);
        try
        {
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(0, child.ExitCode);
        }
        finally { if (!child.HasExited) child.Kill(); }
    }

    [InteractiveTokenFact]
    public void DisposingExecutionCapabilityDoesNotDisposeIdentity()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var current = Process.GetCurrentProcess();
        var context = new BackendUserContext(identity.User!, Environment.UserName,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), current.SessionId);
        using var desktop = (DesktopUserIdentity)Activator.CreateInstance(typeof(DesktopUserIdentity),
            BindingFlags.NonPublic | BindingFlags.Instance, null, [ExecutionToken.Duplicate(identity.AccessToken), context], null)!;
        using (var execution = ExecutionToken.Acquire(desktop)) { }
        Assert.NotNull(desktop.TryGetContext());
        using var second = ExecutionToken.Acquire(desktop);
    }
}

public sealed class InteractiveTokenFactAttribute : FactAttribute
{
    public InteractiveTokenFactAttribute()
    {
        using var identity = WindowsIdentity.GetCurrent();
        using var process = Process.GetCurrentProcess();
        if (process.SessionId <= 0 || !new WindowsPrincipal(identity).IsInRole(
            new SecurityIdentifier(WellKnownSidType.InteractiveSid, null)))
            Skip = "Requires a real interactive Windows token; service/CI tokens cannot establish this invariant.";
    }
}
