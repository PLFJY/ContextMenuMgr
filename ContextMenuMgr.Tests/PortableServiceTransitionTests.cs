#if CONTEXTMENUMGR_IN_PROCESS
using System.ComponentModel;
using ContextMenuMgr.Backend.Services;
using ContextMenuMgr.Contracts;
using ContextMenuMgr.Frontend.Services;
using Xunit;

namespace ContextMenuMgr.Tests;

public sealed class PortableServiceTransitionTests
{
    [Fact]
    public async Task ProductionScmPreflightDoesNotStopWithoutUserConfirmation()
    {
        var statusBefore = PortableServiceStartup.GetCurrentStatus();
        var confirmations = 0;
        var stops = 0;
        var retries = 0;

        var allowed = await PortableServiceTransition.PrepareAsync(PortableServiceStartup.GetCurrentStatus,
            () => stops++,
            () => { confirmations++; return Task.FromResult(false); },
            _ => { retries++; return Task.FromResult(false); }, TimeSpan.FromSeconds(3));

        Assert.Equal(0, stops);
        if (statusBefore is PortableServiceStatus.Absent or PortableServiceStatus.Stopped)
        {
            Assert.True(allowed);
            Assert.Equal(0, confirmations);
            Assert.Equal(0, retries);
            Assert.Equal(statusBefore, PortableServiceStartup.GetCurrentStatus());
        }
        else if (statusBefore is PortableServiceStatus.Running or PortableServiceStatus.Paused)
        {
            Assert.False(allowed);
            Assert.Equal(1, confirmations);
            Assert.Equal(0, retries);
            Assert.Equal(statusBefore, PortableServiceStartup.GetCurrentStatus());
        }
        else Assert.InRange(retries, 0, 1);
    }

    [Theory]
    [InlineData(PortableServiceStatus.Absent)]
    [InlineData(PortableServiceStatus.Stopped)]
    public async Task AbsentOrStoppedServiceDoesNotRequestStopOrConsent(PortableServiceStatus status)
        => Assert.True(await PortableServiceTransition.PrepareAsync(() => status, Unexpected, UnexpectedConfirmation,
            UnexpectedRetry, TimeSpan.FromSeconds(1)));

    [Fact]
    public async Task TransitionalServiceSettlesBeforeConsentAndStop()
    {
        var states = new Queue<PortableServiceStatus>([
            PortableServiceStatus.StartPending, PortableServiceStatus.Running, PortableServiceStatus.Running,
            PortableServiceStatus.StopPending, PortableServiceStatus.Stopped]);
        var confirmed = false;
        var stops = 0;
        Assert.True(await PortableServiceTransition.PrepareAsync(states.Dequeue, () => { Assert.True(confirmed); stops++; },
            () => Task.FromResult(confirmed = true), UnexpectedRetry, TimeSpan.FromSeconds(4)));
        Assert.Empty(states);
        Assert.Equal(1, stops);
    }

    [Fact]
    public async Task AlreadyStoppingServiceDoesNotReceiveAnotherStop()
    {
        var states = new Queue<PortableServiceStatus>([PortableServiceStatus.StopPending, PortableServiceStatus.Stopped]);
        Assert.True(await PortableServiceTransition.PrepareAsync(states.Dequeue, Unexpected, UnexpectedConfirmation,
            UnexpectedRetry, TimeSpan.FromSeconds(2)));
    }

    [Fact]
    public async Task StopFailureReportsOriginalErrorAndRetryRechecksScm()
    {
        var stops = 0;
        var prompts = 0;
        var retries = 0;
        Assert.True(await PortableServiceTransition.PrepareAsync(
            () => stops == 2 ? PortableServiceStatus.Stopped : PortableServiceStatus.Running,
            () => { if (++stops == 1) throw new Win32Exception(5); },
            () => { prompts++; return Task.FromResult(true); },
            ex => { Assert.Equal(5, Assert.IsType<Win32Exception>(ex).NativeErrorCode); retries++; return Task.FromResult(true); },
            TimeSpan.FromSeconds(3)));
        Assert.Equal(1, prompts);
        Assert.Equal(1, retries);
    }

    [Fact]
    public async Task CancelAndTimeoutNeverStartLocalRuntime()
    {
        Assert.False(await PortableServiceTransition.PrepareAsync(() => PortableServiceStatus.Running, Unexpected,
            () => Task.FromResult(false), UnexpectedRetry, TimeSpan.FromSeconds(2)));
        Assert.False(await PortableServiceTransition.PrepareAsync(() => PortableServiceStatus.StopPending, Unexpected,
            UnexpectedConfirmation, ex =>
            {
                Assert.IsType<TimeoutException>(ex);
                Assert.Contains("StopPending", ex.Message);
                return Task.FromResult(false);
            }, TimeSpan.Zero));
    }

    [Fact]
    public async Task AsyncConsentRechecksScmAndCancellationDoesNotStop()
    {
        var reply = new TaskCompletionSource<bool>();
        var status = PortableServiceStatus.Running;
        var pending = PortableServiceTransition.PrepareAsync(() => status, Unexpected,
            () => reply.Task, UnexpectedRetry, TimeSpan.FromSeconds(2));
        Assert.False(pending.IsCompleted);
        status = PortableServiceStatus.Stopped;
        reply.SetResult(false);
        Assert.False(await pending);

        reply = new TaskCompletionSource<bool>();
        status = PortableServiceStatus.Running;
        pending = PortableServiceTransition.PrepareAsync(() => status, Unexpected,
            () => reply.Task, UnexpectedRetry, TimeSpan.FromSeconds(2));
        status = PortableServiceStatus.Stopped;
        reply.SetResult(true);
        Assert.True(await pending);
    }

    [Fact]
    public async Task RecheckDeniesStateRecoveryAndResetBeforeTheyWrite()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "ContextMenuMgr-ServiceConflict-" + Guid.NewGuid().ToString("N"))).FullName;
        try
        {
            var path = Path.Combine(root, "state.json");
            File.WriteAllText(path, "{ malformed");
            var state = new ContextMenuStateStore(path, quarantineDirectory: Path.Combine(root, "Quarantine"),
                ensureWritable: () => throw new PortableServiceConflictException("The service has restarted."));
            await Assert.ThrowsAsync<PortableServiceConflictException>(() => state.LoadAsync(default));
            await Assert.ThrowsAsync<PortableServiceConflictException>(() => state.ResetAsync(default));
            await Assert.ThrowsAsync<PortableServiceConflictException>(() => state.SaveAsync([], default));
            Assert.Equal("{ malformed", File.ReadAllText(path));
            Assert.False(Directory.Exists(Path.Combine(root, "Quarantine")));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static void Unexpected() => throw new Xunit.Sdk.XunitException("Unexpected stop request.");
    private static Task<bool> UnexpectedConfirmation() => throw new Xunit.Sdk.XunitException("Unexpected confirmation request.");
    private static Task<bool> UnexpectedRetry(Exception exception) => throw new Xunit.Sdk.XunitException(exception.ToString());
}
#endif
