using ContextMenuMgr.Backend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class Windows11ClsidImpactCacheTests
{
    [Fact]
    public async Task ConcurrentRequestsForSameSid_ShareOneScan()
    {
        var scanCount = 0;
        using var release = new ManualResetEventSlim();
        IReadOnlyList<PackagedContextMenuDefinition> definitions = [];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            return new Windows11ClsidImpactIndex(defs);
        });

        var first = cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        var second = cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        release.Set();

        await Task.WhenAll(first, second);
        Assert.Equal(1, scanCount);
    }

    [Fact]
    public async Task CanceledCaller_DoesNotCancelSharedScan()
    {
        var scanCount = 0;
        using var release = new ManualResetEventSlim();
        IReadOnlyList<PackagedContextMenuDefinition> definitions = [];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            return new Windows11ClsidImpactIndex(defs);
        });
        using var cancellation = new CancellationTokenSource();

        var canceledCall = cache.GetAsync("S-1-5-21-100", definitions, cancellation.Token);
        var survivingCall = cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => canceledCall);
        release.Set();

        await survivingCall;
        Assert.Equal(1, scanCount);
    }

    [Fact]
    public async Task ExpiredResult_IsScannedAgain()
    {
        var scanCount = 0;
        IReadOnlyList<PackagedContextMenuDefinition> definitions = [];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            return new Windows11ClsidImpactIndex(defs);
        }, TimeSpan.Zero);

        await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);

        Assert.Equal(2, scanCount);
    }

    [Fact]
    public async Task SlowScan_ReturnsPendingWithoutCancelingSharedScan()
    {
        var scanCount = 0;
        using var release = new ManualResetEventSlim();
        IReadOnlyList<PackagedContextMenuDefinition> definitions = [];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            return new Windows11ClsidImpactIndex(defs);
        }, maxBlockingWait: TimeSpan.FromMilliseconds(200));

        var pending = await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        Assert.Null(pending);
        Assert.Null(await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None));
        release.Set();

        Windows11ClsidImpactIndex? ready = null;
        for (var attempt = 0; attempt < 50 && ready is null; attempt++)
        {
            ready = await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
            if (ready is null) await Task.Delay(20);
        }
        Assert.NotNull(ready);
        Assert.Equal(1, scanCount);
    }

    [Fact]
    public async Task NewDeclarations_RebuildForSameSid()
    {
        var scanCount = 0;
        IReadOnlyList<PackagedContextMenuDefinition> first =
            [CreateDefinition("Contoso.Package_1.0.0.0_x64__abc")];
        IReadOnlyList<PackagedContextMenuDefinition> second =
            [CreateDefinition("Contoso.Package_2.0.0.0_x64__abc")];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            return new Windows11ClsidImpactIndex(defs);
        });

        await cache.GetAsync("S-1-5-21-100", first, CancellationToken.None);
        await cache.GetAsync("S-1-5-21-100", second, CancellationToken.None);

        Assert.Equal(2, scanCount);
    }

    [Fact]
    public async Task DifferentSids_DoNotShareResults()
    {
        var scanCount = 0;
        IReadOnlyList<PackagedContextMenuDefinition> definitions = [];
        var cache = new Windows11ClsidImpactCache((_, defs) =>
        {
            Interlocked.Increment(ref scanCount);
            return new Windows11ClsidImpactIndex(defs);
        });

        await cache.GetAsync("S-1-5-21-100", definitions, CancellationToken.None);
        await cache.GetAsync("S-1-5-21-200", definitions, CancellationToken.None);

        Assert.Equal(2, scanCount);
    }

    private static PackagedContextMenuDefinition CreateDefinition(string fullName)
    {
        const string clsid = "{C7E29CB0-9691-4DE8-B72B-6719DDC0B4A1}";
        const string installPath = @"C:\Program Files\WindowsApps\Contoso.Package";
        return new PackagedContextMenuDefinition(
            clsid,
            "Test Shell Extension",
            new PackagedContextMenuPackage(
                fullName,
                "Contoso.Package_abc",
                "Contoso.Package",
                "Contoso Package",
                "Contoso Ltd.",
                installPath,
                Path.Combine(installPath, "AppxManifest.xml")),
            [new PackagedContextMenuVerb("Open", clsid, "File: .txt")],
            new PackagedComServer(
                clsid,
                Path.Combine(installPath, "ext.dll"),
                "ext.dll",
                "Test Shell Extension",
                "OpenCommand",
                "SurrogateServer"),
            ["File: .txt"]);
    }
}
