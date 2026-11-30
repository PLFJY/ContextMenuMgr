#if CONTEXTMENUMGR_IN_PROCESS
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using ContextMenuMgr.Frontend.ViewModels;
using Microsoft.Win32.SafeHandles;
using System.Reflection;
using Xunit;

namespace ContextMenuMgr.Tests;

[CollectionDefinition("In-process bootstrap identity", DisableParallelization = true)]
public sealed class InProcessBootstrapIdentityCollection { }

[Collection("In-process bootstrap identity")]
public sealed class InProcessWorkspaceReadinessTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "ContextMenuMgr-Workspace-" + Guid.NewGuid().ToString("N"));

    [Fact]
    public async Task InitializeAsync_EnablesCachedAndFreshMenuMutationAndEditingControls()
    {
        Directory.CreateDirectory(_root);
        var cachedEntry = Entry("cached");
        var freshEntry = Entry("fresh");
        var snapshotReads = 0;
        var logger = new FileLogger(Path.Combine(_root, "backend.log"));
        await using var cache = new MenuListCacheService(Path.Combine(_root, "cache"), null);
        var transport = new InProcessBackendTransport((request, _, _) =>
        {
            var response = request.Command switch
            {
                PipeCommand.GetSnapshot => new PipeResponse
                {
                    Success = true,
                    SnapshotIsComplete = true,
                    Items = Interlocked.Increment(ref snapshotReads) == 1
                        ? [cachedEntry]
                        : [cachedEntry, freshEntry]
                },
                _ => new PipeResponse { Success = true }
            };
            return Task.FromResult(new BackendDispatchResult(response));
        }, () => null, logger);
        var client = new BackendClient(transport, cache, new MenuListActivityService());
        Assert.Single(await client.GetSnapshotAsync(CancellationToken.None)); // Populate the real client cache.

        var settings = new FrontendSettingsService(null, Path.Combine(_root, "frontend-settings.json"));
        var localization = new LocalizationService(settings);
        var bootstrapUser = InstallFixtureBootstrapUser();
        try
        {
            await using var workspace = new ContextMenuWorkspaceService(client, null!, null!, null!, null!, null!,
                new IconPreviewService(), localization, settings, null!, null!);

            Assert.False(workspace.IsBackendReady);
            await workspace.InitializeAsync(suppressBootstrapPrompt: true);

            Assert.True(workspace.IsBackendReady);
            Assert.Equal(2, workspace.Items.Count);
            var cached = Assert.Single(workspace.Items, item => item.Id == cachedEntry.Id);
            var fresh = Assert.Single(workspace.Items, item => item.Id == freshEntry.Id);
            Assert.True(cached.IsBackendAvailable);
            Assert.True(cached.CanToggle);
            Assert.True(cached.CanEditCommandText);
            Assert.True(fresh.IsBackendAvailable);
            Assert.True(fresh.CanToggle);
            Assert.True(fresh.CanEditCommandText);
            Assert.True(client.IsConnected);
        }
        finally
        {
            RemoveFixtureBootstrapUser(bootstrapUser);
        }
    }

    [Fact]
    public async Task InitializeAsync_WhenLocalConnectionFails_KeepsReadinessFalse()
    {
        Directory.CreateDirectory(_root);
        var logger = new FileLogger(Path.Combine(_root, "backend.log"));
        await using var cache = new MenuListCacheService(Path.Combine(_root, "cache"), null);
        var transport = new InProcessBackendTransport((request, _, _) => Task.FromResult(
            request.Command == PipeCommand.Ping
                ? new BackendDispatchResult(new PipeResponse { Success = false, Message = "fixture connection failure" })
                : new BackendDispatchResult(new PipeResponse { Success = true })), () => null, logger);
        var client = new BackendClient(transport, cache, new MenuListActivityService());
        var settings = new FrontendSettingsService(null, Path.Combine(_root, "frontend-settings.json"));
        var localization = new LocalizationService(settings);
        var serviceManager = DispatchProxy.Create<IBackendServiceManager, NoServiceManager>();
        var bootstrapUser = InstallFixtureBootstrapUser();
        try
        {
            await using var workspace = new ContextMenuWorkspaceService(client, serviceManager, null!, null!, null!, null!,
                new IconPreviewService(), localization, settings, null!, null!);

            await workspace.InitializeAsync(suppressBootstrapPrompt: true);

            Assert.False(workspace.IsBackendReady);
            Assert.True(workspace.HasMenuLoadFailure);
        }
        finally
        {
            RemoveFixtureBootstrapUser(bootstrapUser);
        }
    }

    [Fact]
    public async Task SetEnabledAsync_IgnoresLegacyProtectionPreferenceAndReachesLocalBackend()
    {
        Directory.CreateDirectory(_root);
        var item = Entry("legacy-protection-gate") with
        {
            BackendRegistryPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\Classes\*\shell\legacy-protection-gate",
            RegistryPath = @"*\shell\legacy-protection-gate",
            SourceRootPath = @"*\shell"
        };
        var mutationRequests = 0;
        var logger = new FileLogger(Path.Combine(_root, "backend.log"));
        await using var cache = new MenuListCacheService(Path.Combine(_root, "cache"), null);
        var transport = new InProcessBackendTransport((request, _, _) =>
        {
            if (request.Command != PipeCommand.Ping && request.Command == PipeCommand.SetEnabled)
            {
                Interlocked.Increment(ref mutationRequests);
                return Task.FromResult(new BackendDispatchResult(new PipeResponse
                {
                    Success = true,
                    Item = request.Item! with { IsEnabled = request.Enable!.Value }
                }));
            }

            return Task.FromResult(new BackendDispatchResult(request.Command == PipeCommand.GetSnapshot
                ? new PipeResponse { Success = true, SnapshotIsComplete = true, Items = [item] }
                : new PipeResponse { Success = true }));
        }, () => null, logger);
        var client = new BackendClient(transport, cache, new MenuListActivityService());
        var settings = new FrontendSettingsService(null, Path.Combine(_root, "frontend-settings.json"));
        settings.UpdateLockNewContextMenuItems(true);
        var localization = new LocalizationService(settings);
        var bootstrapUser = InstallFixtureBootstrapUser();
        try
        {
            await using var workspace = new ContextMenuWorkspaceService(client, null!, null!, null!, null!, null!,
                new IconPreviewService(), localization, settings, null!, null!);
            await workspace.InitializeAsync(suppressBootstrapPrompt: true);

            Assert.True(settings.Current.LockNewContextMenuItems);
            Assert.True(await workspace.SetEnabledAsync(Assert.Single(workspace.Items), enable: true));
            Assert.Equal(1, mutationRequests);
        }
        finally
        {
            RemoveFixtureBootstrapUser(bootstrapUser);
        }
    }

    private static ContextMenuEntry Entry(string id) => new()
    {
        Id = $@"*\shell|{id}",
        Category = ContextMenuCategory.File,
        EntryKind = ContextMenuEntryKind.ShellVerb,
        KeyName = id,
        DisplayName = id,
        EditableText = id,
        CommandText = $"\"C:\\{id}.exe\" %1",
        CanEditCommandText = true,
        IsPresentInRegistry = true,
        IsEnabled = false
    };

    private static PortableInteractiveUser InstallFixtureBootstrapUser()
    {
        // Workspace construction also constructs the disabled In-process OpenWith queue,
        // which requires the same verified-host context as the real app bootstrap.
        var userField = typeof(InProcessBootstrap).GetField("_user", BindingFlags.NonPublic | BindingFlags.Static)!;
        Assert.Null(userField.GetValue(null));
        var context = new BackendUserContext("S-1-5-21-1-2-3-1001", "Fixture", "C:\\Fixture", "C:\\Fixture", "C:\\Fixture", 1);
        var user = (PortableInteractiveUser)Activator.CreateInstance(typeof(PortableInteractiveUser),
            BindingFlags.Instance | BindingFlags.NonPublic, binder: null,
            args: [new SafeAccessTokenHandle(), context], culture: null)!;
        userField.SetValue(null, user);
        return user;
    }

    private static void RemoveFixtureBootstrapUser(PortableInteractiveUser user)
    {
        typeof(InProcessBootstrap).GetField("_user", BindingFlags.NonPublic | BindingFlags.Static)!.SetValue(null, null);
        user.Dispose();
    }

    public class NoServiceManager : DispatchProxy
    {
        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
            => targetMethod?.Name == nameof(IBackendServiceManager.IsServiceInstalled)
                ? false
                : throw new NotSupportedException($"Unexpected service manager call: {targetMethod?.Name}");
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
#endif
