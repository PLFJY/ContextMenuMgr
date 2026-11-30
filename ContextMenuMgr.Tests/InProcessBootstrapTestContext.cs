#if CONTEXTMENUMGR_IN_PROCESS
using System.Reflection;
using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

// Frontend-only fixtures need the verified current-user context snapshot when
// constructing SID-scoped approval views. The empty token is intentionally not
// usable: these tests must not perform impersonated filesystem or registry work.
public sealed class InProcessBootstrapTestContext : IDisposable
{
    private readonly FieldInfo _userField;
    private readonly object _user;

    public InProcessBootstrapTestContext()
    {
        var bootstrapType = typeof(ContextMenuWorkspaceService).Assembly
            .GetType("ContextMenuMgr.Frontend.Services.InProcessBootstrap", throwOnError: true)!;
        _userField = bootstrapType.GetField("_user", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Null(_userField.GetValue(null));

        var context = new BackendUserContext(
            WindowsIdentity.GetCurrent().User ?? throw new InvalidOperationException("The current test user SID is unavailable."),
            Environment.UserName,
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            Process.GetCurrentProcess().SessionId);
        var userType = bootstrapType.Assembly.GetType("ContextMenuMgr.Frontend.Services.PortableInteractiveUser", throwOnError: true)!;
        _user = Activator.CreateInstance(userType, BindingFlags.Instance | BindingFlags.NonPublic,
            binder: null, args: [new SafeAccessTokenHandle(), context], culture: null)!;
        _userField.SetValue(null, _user);
    }

    public void Dispose()
    {
        _userField.SetValue(null, null);
        if (_user is IDisposable disposable)
            disposable.Dispose();
    }
}
#endif
