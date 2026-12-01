using Avalonia;
using Avalonia.Input;
using DeskMate.App;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class ShellActionAndOverlayMenuTests
{
    [Theory]
    [InlineData(SessionState.Idle, false, false)]
    [InlineData(SessionState.Idle, true, false)]
    [InlineData(SessionState.Preflight, false, false)]
    [InlineData(SessionState.SelectingSource, false, false)]
    [InlineData(SessionState.Disclosure, false, false)]
    [InlineData(SessionState.Connecting, false, true)]
    [InlineData(SessionState.Connecting, true, false)]
    [InlineData(SessionState.Active, false, true)]
    [InlineData(SessionState.Active, true, false)]
    [InlineData(SessionState.Interrupted, false, true)]
    [InlineData(SessionState.Interrupted, true, false)]
    [InlineData(SessionState.ReselectingSource, false, false)]
    [InlineData(SessionState.Stopping, false, false)]
    [InlineData(SessionState.Stopping, true, false)]
    public void CanStopSession_MatchesStateAndTemporaryPreviewRules(
        SessionState sessionState,
        bool isTemporaryPreview,
        bool expectedCanStop)
    {
        Assert.Equal(expectedCanStop, ShellSessionPolicy.CanStopSession(sessionState, isTemporaryPreview));
    }

    [Theory]
    [InlineData(PointerUpdateKind.LeftButtonPressed, true, false, true)]
    [InlineData(PointerUpdateKind.LeftButtonPressed, true, true, false)]
    [InlineData(PointerUpdateKind.LeftButtonPressed, false, false, false)]
    [InlineData(PointerUpdateKind.RightButtonPressed, false, false, false)]
    [InlineData(PointerUpdateKind.RightButtonPressed, true, false, false)]
    [InlineData(PointerUpdateKind.MiddleButtonPressed, false, false, false)]
    [InlineData(PointerUpdateKind.LeftButtonReleased, false, false, false)]
    [InlineData(PointerUpdateKind.RightButtonReleased, false, false, false)]
    public void OverlayPointerPolicy_StrictlyIgnoresRightClickAndNonDragInputs(
        PointerUpdateKind updateKind,
        bool isLeftButtonPressed,
        bool isAlreadyDragging,
        bool expectedBeginDrag)
    {
        Assert.Equal(
            expectedBeginDrag,
            OverlayPointerPolicy.ShouldBeginDrag(updateKind, isLeftButtonPressed, isAlreadyDragging));
    }

    [Fact]
    public void RightClickCheck_DoesNotTriggerDragOrAlterSavedOverlayPosition()
    {
        var store = new MockUiStateStore();
        store.SetSessionOverlayPosition(420, 160);
        var original = store.SessionOverlayPosition;

        var shouldDrag = OverlayPointerPolicy.ShouldBeginDrag(
            PointerUpdateKind.RightButtonPressed,
            isLeftButtonPressed: false,
            isAlreadyDragging: false);

        Assert.False(shouldDrag);
        Assert.Equal(original, store.SessionOverlayPosition);
    }

    [Fact]
    public void SharedShellHandler_StopSession_InvokesCoordinatorPathIdenticallyToHome()
    {
        var store = new MockUiStateStore();
        store.SetCloseBehavior(CloseBehavior.HideToTray);
        var coordinator = new MockSessionCoordinator(store);
        var now = DateTimeOffset.UtcNow.AddSeconds(-5);
        coordinator.PreviewActive("example-a-guided", CaptureSource.Window, microphoneEnabled: false, now);

        var host = new CoordinatorShellHost(coordinator);
        var shell = new DesktopShellActionHandler(host);

        Assert.True(shell.CanStopSession);
        Assert.True(shell.CanStopForOverlay(isTemporaryPreview: false));
        Assert.False(shell.CanStopForOverlay(isTemporaryPreview: true));

        // Disabled during idle temporary preview even if inspected through overlay helper.
        Assert.False(shell.StopSession(isTemporaryPreview: true));
        Assert.Equal(SessionState.Active, coordinator.State);

        // Shared stop triggers the exact same BeginStopping transition as Home's Stop Session button.
        Assert.True(shell.StopSession(isTemporaryPreview: false));
        Assert.Equal(SessionState.Stopping, coordinator.State);
        Assert.False(shell.CanStopSession);
        Assert.False(shell.StopSession());

        coordinator.CompleteStopping();
        Assert.Equal(SessionState.Idle, coordinator.State);
    }

    [Fact]
    public void SharedShellHandler_CloseApplicationCompletely_StopsSessionAndShutsDownEvenWhenHideToTray()
    {
        var store = new MockUiStateStore();
        store.SetCloseBehavior(CloseBehavior.HideToTray);
        var coordinator = new MockSessionCoordinator(store);
        var now = DateTimeOffset.UtcNow.AddSeconds(-5);
        coordinator.PreviewActive("example-a-guided", CaptureSource.Window, microphoneEnabled: false, now);

        var host = new CoordinatorShellHost(coordinator);
        var shell = new DesktopShellActionHandler(host);

        var cleanupOrder = new List<string>();
        shell.RegisterShutdownCleanup(() => cleanupOrder.Add("capture-hook"));
        shell.RegisterShutdownCleanup(() => throw new InvalidOperationException("simulated cleanup failure"));
        shell.RegisterShutdownCleanup(() => cleanupOrder.Add("tray-hook"));

        // Confirm MainWindow's title-bar close guard still hides under HideToTray when a restore surface is active.
        Assert.Equal(
            MainWindowCloseDisposition.HideToBackground,
            ExitGuardPolicy.ResolveCloseDisposition(
                store.Settings.CloseBehavior,
                coordinator.State,
                isForceShutdown: false,
                isApplicationOrOsShutdown: false,
                hasRestoreSurface: true));

        // Explicit "Close DeskMate" unconditionally bypasses HideToTray and ConfirmCloseSessionDialog.
        shell.CloseApplicationCompletely();

        Assert.True(shell.IsShuttingDown);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.False(coordinator.ActiveTimeIsRunning);
        Assert.Equal(1, host.FinalizeShutdownCalls);
        Assert.Equal(1, host.ShutdownCalls);
        Assert.Equal(["capture-hook", "tray-hook"], cleanupOrder);

        // Subsequent Open/Stop/Close calls after shutdown starts are safe no-ops.
        shell.OpenMainWindow();
        Assert.False(shell.StopSession());
        shell.CloseApplicationCompletely();
        Assert.Equal(0, host.OpenCalls);
        Assert.Equal(1, host.ShutdownCalls);
    }

    [Fact]
    public void SharedShellHandler_OpenMainWindow_DelegatesToSingleHostRestorePath()
    {
        var coordinator = new MockSessionCoordinator();
        var host = new CoordinatorShellHost(coordinator);
        var shell = new DesktopShellActionHandler(host);

        shell.OpenMainWindow();

        Assert.Equal(1, host.OpenCalls);
    }

    [Fact]
    public void SharedShellHandler_EnsureMainWindowVisibleIfNoTray_RespectsTrayPresence()
    {
        var coordinator = new MockSessionCoordinator();
        var hostWithoutTray = new CoordinatorShellHost(coordinator) { HasLiveSystemTray = false };
        var shellWithoutTray = new DesktopShellActionHandler(hostWithoutTray);
        shellWithoutTray.EnsureMainWindowVisibleIfNoTray();
        Assert.Equal(1, hostWithoutTray.EnsureVisibleCalls);

        var hostWithTray = new CoordinatorShellHost(coordinator) { HasLiveSystemTray = true };
        var shellWithTray = new DesktopShellActionHandler(hostWithTray);
        shellWithTray.EnsureMainWindowVisibleIfNoTray();
        Assert.Equal(0, hostWithTray.EnsureVisibleCalls);
    }

    private sealed class CoordinatorShellHost(MockSessionCoordinator coordinator) : IDesktopShellHost
    {
        public SessionState CurrentSessionState => coordinator.State;
        public bool HasLiveSystemTray { get; set; }
        public int OpenCalls { get; private set; }
        public int EnsureVisibleCalls { get; private set; }
        public int FinalizeShutdownCalls { get; private set; }
        public int ShutdownCalls { get; private set; }

        public void ShowRestoreAndActivateMainWindow() => OpenCalls++;

        public void EnsureMainWindowVisibleIfNoTray() => EnsureVisibleCalls++;

        public bool StopActiveOrConnectingSession()
        {
            var now = DateTimeOffset.UtcNow;
            switch (coordinator.State)
            {
                case SessionState.Connecting:
                    coordinator.CancelConnecting();
                    return true;
                case SessionState.Active:
                case SessionState.Interrupted:
                    coordinator.BeginStopping(now);
                    return true;
                default:
                    return false;
            }
        }

        public void FinalizeSessionForShutdown()
        {
            FinalizeShutdownCalls++;
            if (coordinator.State != SessionState.Idle)
            {
                coordinator.ResetPreview(DateTimeOffset.UtcNow);
            }
        }

        public void CloseAllWindowsAndShutdown() => ShutdownCalls++;
    }
}
