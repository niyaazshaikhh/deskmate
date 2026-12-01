using Avalonia;
using Avalonia.Input;
using DeskMate.App;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class DesktopUxEssentialsTests
{
    [Theory]
    [InlineData(Key.OemComma, KeyModifiers.Control, true, "Settings")]
    [InlineData(Key.OemComma, KeyModifiers.None, false, "")]
    [InlineData(Key.OemComma, KeyModifiers.Control | KeyModifiers.Shift, false, "")]
    [InlineData(Key.D1, KeyModifiers.Control, true, "Home")]
    [InlineData(Key.D2, KeyModifiers.Control, true, "Model")]
    [InlineData(Key.D3, KeyModifiers.Control, true, "Capture")]
    [InlineData(Key.D4, KeyModifiers.Control, true, "History")]
    [InlineData(Key.D5, KeyModifiers.Control, true, "Settings")]
    [InlineData(Key.D6, KeyModifiers.Control, true, "About")]
    [InlineData(Key.NumPad5, KeyModifiers.Control, true, "Settings")]
    [InlineData(Key.D7, KeyModifiers.Control, false, "")]
    public void WindowShortcutRouter_ResolvesNavigationTabs(
        Key key,
        KeyModifiers modifiers,
        bool expectedMatched,
        string expectedTab)
    {
        var matched = WindowShortcutRouter.TryResolveNavigationTab(key, modifiers, out var tabName);

        Assert.Equal(expectedMatched, matched);
        Assert.Equal(expectedTab, tabName);
    }

    [Theory]
    [InlineData(false, false, false, false)]
    [InlineData(true, false, false, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, true, true)]
    public void WindowShortcutRouter_SuppressesDuringModalRecordingOrTextEntry(
        bool isModalOpen,
        bool isShortcutRecording,
        bool isTextEntryFocused,
        bool expectedSuppressed)
    {
        var suppressed = WindowShortcutRouter.ShouldSuppressWindowShortcuts(
            isModalOpen,
            isShortcutRecording,
            isTextEntryFocused);

        Assert.Equal(expectedSuppressed, suppressed);
    }

    [Theory]
    [InlineData(true, true, true, true, EscapeLayerAction.CloseModal)]
    [InlineData(false, true, true, true, EscapeLayerAction.CancelShortcutRecording)]
    [InlineData(false, false, true, true, EscapeLayerAction.CloseComboBox)]
    [InlineData(false, false, false, true, EscapeLayerAction.CloseHistoryInspector)]
    [InlineData(false, false, false, false, EscapeLayerAction.None)]
    public void LayeredEscapePolicy_EnforcesDismissalPriority(
        bool hasOpenModal,
        bool isShortcutRecording,
        bool hasOpenComboBox,
        bool hasOpenHistoryInspector,
        EscapeLayerAction expected)
    {
        var actual = LayeredEscapePolicy.ResolveLayer(
            hasOpenModal,
            isShortcutRecording,
            hasOpenComboBox,
            hasOpenHistoryInspector);

        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Active, true)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Connecting, true)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Idle, false)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Interrupted, false)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Stopping, false)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Active, false)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Connecting, false)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Idle, false)]
    public void ExitGuardPolicy_OnlyConfirmsWhenClosingApplicationWithActiveOrConnectingSession(
        CloseBehavior closeBehavior,
        SessionState sessionState,
        bool expectedConfirm)
    {
        var shouldConfirm = ExitGuardPolicy.ShouldConfirmClose(closeBehavior, sessionState);

        Assert.Equal(expectedConfirm, shouldConfirm);
    }

    [Theory]
    [InlineData(CloseBehavior.HideToTray, SessionState.Active, false, false, true, MainWindowCloseDisposition.HideToBackground)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Idle, false, false, false, MainWindowCloseDisposition.CloseNormally)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Idle, false, false, true, MainWindowCloseDisposition.HideToBackground)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Active, false, false, true, MainWindowCloseDisposition.PromptConfirmSessionExit)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Connecting, false, false, false, MainWindowCloseDisposition.PromptConfirmSessionExit)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Idle, false, false, true, MainWindowCloseDisposition.CloseNormally)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Active, true, false, true, MainWindowCloseDisposition.ForceShutdownImmediately)]
    [InlineData(CloseBehavior.CloseApplication, SessionState.Active, true, false, true, MainWindowCloseDisposition.ForceShutdownImmediately)]
    [InlineData(CloseBehavior.HideToTray, SessionState.Active, false, true, true, MainWindowCloseDisposition.ForceShutdownImmediately)]
    public void ExitGuardPolicy_ResolveCloseDisposition_CoversHideConfirmAndForceShutdown(
        CloseBehavior closeBehavior,
        SessionState sessionState,
        bool isForceShutdown,
        bool isApplicationOrOsShutdown,
        bool hasRestoreSurface,
        MainWindowCloseDisposition expected)
    {
        var actual = ExitGuardPolicy.ResolveCloseDisposition(
            closeBehavior,
            sessionState,
            isForceShutdown,
            isApplicationOrOsShutdown,
            hasRestoreSurface);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public void SingleModalGate_BlocksReEntrancyUntilExit()
    {
        var gate = new SingleModalGate();

        Assert.False(gate.IsOpen);
        Assert.True(gate.TryEnter());
        Assert.True(gate.IsOpen);
        Assert.False(gate.TryEnter());

        gate.Exit();

        Assert.False(gate.IsOpen);
        Assert.True(gate.TryEnter());
    }

    [Fact]
    public void ClampPositionToWorkArea_KeepsWindowInsideVisibleBoundsAcrossDpiAndMonitors()
    {
        // Primary monitor 1920x1040 @ 1.0 scale, 960x540 window already inside remains untouched.
        Assert.Equal(
            new PixelPoint(480, 250),
            WindowSizing.ClampPositionToWorkArea(480, 250, 960, 540, 0, 0, 1920, 1040, 1.0d));

        // Negative secondary monitor at x=-1920..0, y=40..1080 @ 1.5 scale -> 960*1.5 = 1440px wide, 540*1.5 = 810px tall.
        var clampedRightBottom = WindowSizing.ClampPositionToWorkArea(
            x: 200,
            y: 900,
            logicalWidth: 960,
            logicalHeight: 540,
            workAreaX: -1920,
            workAreaY: 40,
            workAreaWidthPixels: 1920,
            workAreaHeightPixels: 1040,
            scalingFactor: 1.5d);
        Assert.Equal(new PixelPoint(-1440, 270), clampedRightBottom);

        // Off-screen top-left clamps to work area origin.
        var clampedTopLeft = WindowSizing.ClampPositionToWorkArea(
            x: -2500,
            y: -120,
            logicalWidth: 960,
            logicalHeight: 540,
            workAreaX: -1920,
            workAreaY: 40,
            workAreaWidthPixels: 1920,
            workAreaHeightPixels: 1040,
            scalingFactor: 1.5d);
        Assert.Equal(new PixelPoint(-1920, 40), clampedTopLeft);
    }
}
