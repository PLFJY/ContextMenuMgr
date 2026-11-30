using System.Security.Principal;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Tests;

internal static class TestHostIdentityProvider
{
    public static RuntimeHostIdentityProvider? CreateForCurrentUser(FileLogger logger)
        => RuntimeHosting.IsInProcess
            ? new RuntimeHostIdentityProvider(logger, () => WindowsIdentity.GetCurrent().User?.Value)
            : null;
}
