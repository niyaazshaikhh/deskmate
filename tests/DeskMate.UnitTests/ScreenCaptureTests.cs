using DeskMate.App.Capture;
using DeskMate.App.Views;
using DeskMate.Application.Capture;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ScreenCaptureTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private static readonly CaptureStartOptions WindowOptions = new(CaptureSource.Window, 10, 20, TimeSpan.FromSeconds(1));

    [Theory]
    [InlineData(1920, 1080, 1280, 720)]
    [InlineData(800, 600, 800, 600)]
    [InlineData(3200, 1, 1280, 1)]
    public void ScaleFramePreservesAspectAndNeverUpscales(int width, int height, int expectedWidth, int expectedHeight)
    {
        Assert.Equal((expectedWidth, expectedHeight), WindowOptions.ScaleFrame(width, height));
    }

    [Fact]
    public void NativeCaptureIdentifiersAndFramePoolSizeAreExplicit()
    {
        Assert.Equal(Guid.Parse("79C3F95B-31F7-4EC2-A464-632EF5D30760"), WindowsScreenCaptureService.GraphicsCaptureItemIid);
        Assert.Equal(Guid.Parse("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), WindowsScreenCaptureService.GraphicsCaptureItemInteropIid);
        Assert.False(WindowsScreenCaptureService.HasUsableSize(0, 600));
        Assert.False(WindowsScreenCaptureService.HasUsableSize(800, -1));
        Assert.True(WindowsScreenCaptureService.HasUsableSize(800, 600));
    }

    [Fact]
    public async Task NativeStartRejectsMissingOrMismatchedScopeBeforeCallingWinRt()
    {
        var guard = new CaptureScopeGuard();
        await using var capture = new WindowsScreenCaptureService(guard, (_, _) =>
            throw new InvalidOperationException("Target access occurred before scope validation."));
        var token = TestContext.Current.CancellationToken;
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => capture.StartAsync(WindowOptions, token));
        guard.LockToWindow(11, 20, Now);
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => capture.StartAsync(WindowOptions, token));
        guard.LockToWindow(10, 21, Now);
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => capture.StartAsync(WindowOptions, token));
        var fullScreen = WindowOptions with { Source = CaptureSource.FullScreen, WindowHandle = 0, WindowProcessId = 0 };
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => capture.StartAsync(fullScreen, token));
        Assert.False(capture.IsCapturing);
    }

    [Theory]
    [InlineData(CaptureSource.Window, SessionFailureCode.PermissionDenied)]
    [InlineData(CaptureSource.FullScreen, SessionFailureCode.SourceUnavailable)]
    [InlineData(CaptureSource.Window, SessionFailureCode.CaptureSourceLost)]
    [InlineData(CaptureSource.FullScreen, SessionFailureCode.CaptureSourceLost)]
    public async Task StartupFailureCannotActivateEitherSource(CaptureSource source, SessionFailureCode failure)
    {
        var guard = new CaptureScopeGuard();
        var coordinator = CreateConnectingSession(source, guard);
        await using var capture = new UnavailableCapture(failure);
        Assert.False(await coordinator.TryActivateCaptureAsync(capture, TestContext.Current.CancellationToken));
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(failure, coordinator.Failure);
        Assert.False(coordinator.ActiveTimeIsRunning);
        Assert.Null(guard.CurrentLock);
    }

    [Theory]
    [InlineData(CaptureSource.Window, true)]
    [InlineData(CaptureSource.FullScreen, true)]
    [InlineData(CaptureSource.Window, false)]
    [InlineData(CaptureSource.FullScreen, false)]
    public async Task CaptureStartsWithSessionAndClearsMetadataOnStopOrTargetLoss(CaptureSource source, bool targetLoss)
    {
        var token = TestContext.Current.CancellationToken;
        var guard = new CaptureScopeGuard();
        var coordinator = CreateConnectingSession(source, guard);
        await using var capture = new MockScreenCaptureService(guard);
        var frames = 0;
        capture.FrameCaptured += (_, _) => frames++;
        var attempt = coordinator.ConnectionAttempt;
        capture.TargetClosed += (_, _) => Assert.True(coordinator.ReportCaptureLoss(attempt, DateTimeOffset.UtcNow));
        Assert.True(await coordinator.TryActivateCaptureAsync(capture, token));
        Assert.Equal(SessionState.Active, coordinator.State);
        Assert.True(capture.IsCapturing);
        Assert.True(CaptureViewLogic.ResolveStatus(false, capture.IsCapturing).IsActive);

        capture.PublishFrame(new CapturedFrame(new byte[32], "image/jpeg", 640, 480, Now));
        Assert.Equal(1, frames);
        Assert.Equal(1, capture.CapturedFrameCount);
        Assert.Equal(new CapturedFrameMetadata(640, 480, 32, Now), capture.LastFrameMetadata);

        if (targetLoss)
        {
            capture.CloseTarget();
            Assert.Equal(SessionState.Interrupted, coordinator.State);
            Assert.Equal(SessionFailureCode.CaptureSourceLost, coordinator.Failure);
            Assert.False(coordinator.ReportCaptureLoss(attempt, DateTimeOffset.UtcNow));
        }
        else
        {
            await capture.StopAsync(token);
            coordinator.BeginStopping(DateTimeOffset.UtcNow);
            coordinator.CompleteStopping();
            Assert.Equal(SessionState.Idle, coordinator.State);
        }

        Assert.Null(guard.CurrentLock);
        Assert.False(capture.IsCapturing);
        Assert.Equal(0, capture.CapturedFrameCount);
        Assert.Null(capture.LastFrameMetadata);
    }

    private static MockSessionCoordinator CreateConnectingSession(CaptureSource source, CaptureScopeGuard guard)
    {
        var coordinator = new MockSessionCoordinator(captureScopeGuard: guard);
        Assert.Equal(SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", true, source, false, Now));
        var window = source == CaptureSource.Window ? new OpenWindowCandidate(10, "Test", "Test", false, 20) : null;
        Assert.True(coordinator.ChooseSource(source, false, window));
        coordinator.ConfirmDisclosure();
        return coordinator;
    }

    private sealed class UnavailableCapture(SessionFailureCode failure) : IScreenCaptureService
    {
        public bool IsSupported => true;
        public bool IsCapturing => false;
        public long CapturedFrameCount => 0;
        public CapturedFrameMetadata? LastFrameMetadata => null;
        public event EventHandler<CapturedFrame>? FrameCaptured { add { } remove { } }
        public event EventHandler? TargetClosed { add { } remove { } }
        public Task StartAsync(CaptureStartOptions options, CancellationToken cancellationToken) =>
            failure == SessionFailureCode.CaptureSourceLost
                ? Task.CompletedTask
                : Task.FromException(new ScreenCaptureException(failure, "Test"));
        public Task StopAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
