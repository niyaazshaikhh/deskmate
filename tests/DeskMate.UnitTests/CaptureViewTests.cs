using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class CaptureViewTests
{
    [Fact]
    public void StatusBadge_ReflectsIdleAndActiveCaptureStates()
    {
        var idle = CaptureViewLogic.ResolveStatus(isMockSessionActive: false);
        Assert.Equal("Capture is off", idle.Label);
        Assert.False(idle.IsActive);

        var active = CaptureViewLogic.ResolveStatus(isMockSessionActive: true);
        Assert.Equal("Capture active (preview)", active.Label);
        Assert.True(active.IsActive);

        var releaseActive = CaptureViewLogic.ResolveStatus(isMockSessionActive: true, isDebugBuild: false);
        Assert.Equal("Capture active", releaseActive.Label);
        Assert.True(releaseActive.IsActive);

        var localRelease = CaptureViewLogic.ResolveStatus(
            isMockSessionActive: false,
            isLocallyCapturing: true,
            streamingProvider: null,
            isDebugBuild: false);
        Assert.Equal("Capture active (local)", localRelease.Label);
        Assert.DoesNotContain("preview", localRelease.Label, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void SelectionPresentation_UpdatesLabelsTooltipsAndAccessibleNamesForBothModes()
    {
        var windowDefault = CaptureViewLogic.ResolveSelection(CaptureSource.Window);
        Assert.Equal("Default", windowDefault.WindowActionLabel);
        Assert.Equal("Set as default", windowDefault.FullScreenActionLabel);
        Assert.Equal("Capture a Window, selected as the default source", windowDefault.WindowAccessibleName);
        Assert.Equal("Set Capture full Screen as the default source", windowDefault.FullScreenAccessibleName);
        Assert.Equal("Capture a Window is your current default", windowDefault.WindowTooltip);
        Assert.Equal("Set Capture full Screen as the default mode", windowDefault.FullScreenTooltip);

        var fullScreenDefault = CaptureViewLogic.ResolveSelection(CaptureSource.FullScreen);
        Assert.Equal("Set as default", fullScreenDefault.WindowActionLabel);
        Assert.Equal("Default", fullScreenDefault.FullScreenActionLabel);
        Assert.Equal("Set Capture a Window as the default source", fullScreenDefault.WindowAccessibleName);
        Assert.Equal("Capture full Screen, selected as the default source", fullScreenDefault.FullScreenAccessibleName);
        Assert.Equal("Set Capture a Window as the default mode", fullScreenDefault.WindowTooltip);
        Assert.Equal("Capture full Screen is your current default", fullScreenDefault.FullScreenTooltip);
    }

    [Fact]
    public void CaptureAndSettings_SynchronizePresentationLabelsEndToEnd()
    {
        var store = new MockUiStateStore();
        Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
        Assert.Equal("Default", CaptureViewLogic.ResolveSelection(store.Settings.CaptureSource).WindowActionLabel);

        store.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        Assert.Equal(CaptureSource.FullScreen, store.Settings.CaptureSource);
        Assert.Equal("Default", CaptureViewLogic.ResolveSelection(store.Settings.CaptureSource).FullScreenActionLabel);

        store.SetDefaultCaptureSourceFromSettings(CaptureSource.Window);
        Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
        Assert.Equal("Default", CaptureViewLogic.ResolveSelection(store.Settings.CaptureSource).WindowActionLabel);
    }
}
