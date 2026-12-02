using DeskMate.Application.Capture;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class CaptureRuntimeSafetyTests
{
    [Fact]
    public async Task PickerDrainCancelsAllWorkersAndKeepsAdmissionClosedUntilHandoffEnds()
    {
        var ct = TestContext.Current.CancellationToken;
        var queue = new PickerWorkQueue();
        var releaseNativeWork = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var cancellationObserved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var workerCount = 0;
        var workers = Enumerable.Range(0, 8).Select(_ => queue.RunAsync(async token =>
        {
            Interlocked.Increment(ref workerCount);
            using var registration = token.Register(() => cancellationObserved.TrySetResult());
            await releaseNativeWork.Task;
            token.ThrowIfCancellationRequested();
            return 1;
        }, ct)).ToArray();

        try
        {
            Assert.Equal(4, workerCount);
            var drain = queue.DrainPendingWorkAsync(TimeSpan.FromSeconds(5));
            await cancellationObserved.Task.WaitAsync(ct);
            Assert.False(drain.IsCompleted);
            releaseNativeWork.SetResult();

            using (var lease = Assert.IsAssignableFrom<IDisposable>(await drain))
            {
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    queue.RunAsync(_ => Task.FromResult(2), ct));
            }

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Task.WhenAll(workers));
            Assert.Equal(4, workerCount);
            Assert.Equal(2, await queue.RunAsync(_ => Task.FromResult(2), ct));
        }
        finally
        {
            releaseNativeWork.TrySetResult();
        }
    }

    [Fact]
    public async Task PickerDrainTimesOutWithoutLosingTrackOfBlockedNativeWork()
    {
        var ct = TestContext.Current.CancellationToken;
        var queue = new PickerWorkQueue();
        var blockedNativeWork = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = queue.RunAsync(_ => blockedNativeWork.Task, ct);

        try
        {
            Assert.Null(await queue.DrainPendingWorkAsync(TimeSpan.Zero));
            Assert.Null(await queue.DrainPendingWorkAsync(TimeSpan.Zero));
            blockedNativeWork.SetResult(1);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => worker);
            using var lease = Assert.IsAssignableFrom<IDisposable>(
                await queue.DrainPendingWorkAsync(TimeSpan.FromSeconds(5)));
        }
        finally
        {
            blockedNativeWork.TrySetResult(1);
        }
    }

    [Fact]
    public void WatchdogReportsTargetLossWithoutAViewAndStopsWhenUnlocked()
    {
        var now = new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.Zero);
        var guard = new CaptureScopeGuard();
        var coordinator = new MockSessionCoordinator(captureScopeGuard: guard);
        var time = new ManualTimerProvider();
        var target = new OpenWindowCandidate(0x1001, "Editor", "Test", IsMinimized: false, ProcessId: 4242);
        var livePid = target.ProcessId;
        var checks = 0;
        using var watchdog = new SessionWindowWatchdog(guard, (handle, pid) =>
        {
            checks++;
            return handle == target.Handle && pid == livePid;
        }, lost => Assert.True(coordinator.ReportLockedWindowLoss(lost, now.AddSeconds(2))), time);

        Assert.Null(time.Timer);
        coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, now);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, target));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(now);

        var timer = Assert.IsType<ManualTimer>(time.Timer);
        Assert.Equal(TimeSpan.FromSeconds(1), time.Period);
        timer.Tick();
        Assert.Equal(SessionState.Active, coordinator.State);

        livePid++;
        timer.Tick();
        Assert.Equal(SessionState.Interrupted, coordinator.State);
        Assert.Equal(SessionFailureCode.CaptureSourceLost, coordinator.Failure);
        Assert.Equal(CaptureSource.Window, coordinator.SelectedSource);
        Assert.False(guard.IsWindowLocked);
        Assert.True(timer.IsDisposed);
        timer.Tick();
        Assert.Equal(2, checks);
    }

    private sealed class ManualTimerProvider : TimeProvider
    {
        public ManualTimer? Timer { get; private set; }
        public TimeSpan Period { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            Period = period;
            return Timer = new ManualTimer(callback, state);
        }
    }

    private sealed class ManualTimer(TimerCallback callback, object? state) : ITimer
    {
        public bool IsDisposed { get; private set; }

        public void Tick()
        {
            if (!IsDisposed)
            {
                callback(state);
            }
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose() => IsDisposed = true;

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
