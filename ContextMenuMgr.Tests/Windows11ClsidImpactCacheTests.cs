using ContextMenuMgr.Backend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class Windows11ClsidImpactCacheTests
{
    private static readonly IReadOnlyList<PackagedContextMenuDefinition> OneDefinition = [CreateDefinition("Contoso.Package_1.0.0.0_x64__abc")];

    [Fact]
    public async Task ConcurrentRequestsForSameSid_ShareOneScan()
    {
        var scanCount = 0;
        using var release = new ManualResetEventSlim();
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Interlocked.Increment(ref scanCount);
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            index.MarkRegistryScanComplete();
        });

        var first = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        var second = await cache.GetAsync("S-1-5-21-100", [CreateDefinition("Contoso.Package_1.0.0.0_x64__abc")], CancellationToken.None);
        Assert.Same(first, second);
        Assert.False(first.IsComplete);
        release.Set();

        await WaitUntilAsync(() => first.IsComplete);
        Assert.Equal(1, scanCount);
    }

    [Fact]
    public async Task PackageReferencesAreAvailableWhileTheRegistryScanIsPending()
    {
        using var release = new ManualResetEventSlim();
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            index.MarkRegistryScanComplete();
        });

        var index = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        Assert.False(index.IsComplete);
        var impact = index.Get(OneDefinition[0].Clsid);
        Assert.False(impact.IsComplete);
        Assert.Contains(impact.References, static reference => reference.Kind == "Package" && reference.PackageFullName == "Contoso.Package_1.0.0.0_x64__abc");
        release.Set();

        await WaitUntilAsync(() => index.IsComplete);
        Assert.True(index.Get(OneDefinition[0].Clsid).IsComplete);
    }

    [Fact]
    public async Task CanceledCaller_DoesNotCancelSharedScan()
    {
        var scanCount = 0;
        using var release = new ManualResetEventSlim();
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Interlocked.Increment(ref scanCount);
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
            index.MarkRegistryScanComplete();
        });
        using var cancellation = new CancellationTokenSource();

        await cache.GetAsync("S-1-5-21-100", OneDefinition, cancellation.Token);
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cache.GetAsync("S-1-5-21-100", OneDefinition, cancellation.Token));
        release.Set();

        await WaitUntilAsync(() => scanCount == 1 && cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None).Result.IsComplete);
        Assert.Equal(1, scanCount);
    }

    [Fact]
    public async Task ExpiredResult_RefreshesInBackgroundAndKeepsServingTheOldIndex()
    {
        var scanCount = 0;
        using var releaseSecond = new ManualResetEventSlim();
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            var attempt = Interlocked.Increment(ref scanCount);
            if (attempt > 1)
            {
                Assert.True(releaseSecond.Wait(TimeSpan.FromSeconds(5)));
            }
            index.MarkRegistryScanComplete();
        }, TimeSpan.Zero);

        var first = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        await WaitUntilAsync(() => first.IsComplete);

        // The second request starts a refresh but returns the previous complete index immediately.
        var duringRefresh = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        Assert.Same(first, duringRefresh);
        Assert.True(duringRefresh.IsComplete);
        await WaitUntilAsync(() => scanCount == 2);

        releaseSecond.Set();
        await WaitUntilAsync(() => !ReferenceEquals(cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None).Result, first));
        Assert.Equal(2, scanCount);
    }

    [Fact]
    public async Task FailedRefresh_ReplacesWithIncompleteEvidenceInsteadOfStaleComplete()
    {
        var scanCount = 0;
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            var attempt = Interlocked.Increment(ref scanCount);
            if (attempt > 1) throw new InvalidOperationException("simulated scan failure");
            index.MarkRegistryScanComplete();
        }, TimeSpan.Zero);

        var first = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        await WaitUntilAsync(() => first.IsComplete);
        await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        await WaitUntilAsync(() => scanCount == 2);

        await WaitUntilAsync(() => !ReferenceEquals(cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None).Result, first));
        var current = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        Assert.False(current.IsComplete);
        Assert.False(current.Get(OneDefinition[0].Clsid).AllowsAutomaticDisable);
    }

    [Fact]
    public async Task NewDeclarations_RebuildForSameSid()
    {
        var scanCount = 0;
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Interlocked.Increment(ref scanCount);
            index.MarkRegistryScanComplete();
        });
        IReadOnlyList<PackagedContextMenuDefinition> first = [CreateDefinition("Contoso.Package_1.0.0.0_x64__abc")];
        IReadOnlyList<PackagedContextMenuDefinition> second = [CreateDefinition("Contoso.Package_2.0.0.0_x64__abc")];

        var oldIndex = await cache.GetAsync("S-1-5-21-100", first, CancellationToken.None);
        await WaitUntilAsync(() => oldIndex.IsComplete);
        var newIndex = await cache.GetAsync("S-1-5-21-100", second, CancellationToken.None);

        Assert.NotSame(oldIndex, newIndex);
        await WaitUntilAsync(() => newIndex.IsComplete);
        Assert.Equal(2, scanCount);
    }

    [Fact]
    public async Task DifferentSids_DoNotShareResults()
    {
        var scanCount = 0;
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Interlocked.Increment(ref scanCount);
            index.MarkRegistryScanComplete();
        });

        var first = await cache.GetAsync("S-1-5-21-100", OneDefinition, CancellationToken.None);
        var second = await cache.GetAsync("S-1-5-21-200", OneDefinition, CancellationToken.None);

        Assert.NotSame(first, second);
        await WaitUntilAsync(() => first.IsComplete && second.IsComplete);
        Assert.Equal(2, scanCount);
    }

    [Fact]
    public async Task EmptyDefinitions_AreCompleteWithoutAScan()
    {
        var scanCount = 0;
        var cache = new Windows11ClsidImpactCache((_, index) =>
        {
            Interlocked.Increment(ref scanCount);
            index.MarkRegistryScanComplete();
        });

        var index = await cache.GetAsync("S-1-5-21-100", [], CancellationToken.None);

        Assert.True(index.IsComplete);
        Assert.Equal(0, scanCount);
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 200; attempt++)
        {
            if (condition()) return;
            await Task.Delay(10);
        }
        throw new InvalidOperationException("condition was not reached within the test deadline");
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
