using DeskMate.App.Capture;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class WindowPickerAndCaptureFlowTests
{
    private static readonly DateTimeOffset StartUtc = new(2026, 12, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void WindowDiscoveryFilter_ExcludesHiddenCloakedOwnedToolAndOwnProcessWindows()
    {
        var baseline = new Win32WindowInspection(
            Handle: 0x2001,
            IsVisible: true,
            TitleLength: 14,
            Title: "Notes.txt",
            IsCloaked: false,
            ExStyle: 0,
            OwnerHandle: nint.Zero,
            Width: 1200,
            Height: 800,
            IsMinimized: false,
            ProcessId: 4200,
            CurrentProcessId: 1000,
            ClassName: "Notepad");

        Assert.True(WindowDiscoveryFilter.ShouldIncludeWindow(baseline));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { Handle = nint.Zero }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { IsVisible = false }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ProcessId = 1000 }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { TitleLength = 0 }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { Title = "   " }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { IsCloaked = true }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ExStyle = WindowDiscoveryFilter.WsExToolWindow }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ExStyle = WindowDiscoveryFilter.WsExNoActivate }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { OwnerHandle = 0x9999 }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "Progman" }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "Shell_TrayWnd" }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { Width = 0, Height = 0 }));

        // Owned or no-activate windows with explicit WS_EX_APPWINDOW stay discoverable.
        Assert.True(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with
        {
            OwnerHandle = 0x9999,
            ExStyle = WindowDiscoveryFilter.WsExAppWindow
        }));

        // Minimized top-level windows often report zero or offscreen dummy dimensions and remain included.
        Assert.True(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with
        {
            IsMinimized = true,
            Width = 0,
            Height = 0
        }));
    }

    [Fact]
    public void WindowDiscoveryFilter_ComputesAspectPreservingThumbnailDimensionsWithoutUpscaling()
    {
        Assert.Equal((320, 180), WindowDiscoveryFilter.ComputeThumbnailSize(1920, 1080, 320, 180));
        Assert.Equal((120, 180), WindowDiscoveryFilter.ComputeThumbnailSize(800, 1200, 320, 180));
        Assert.Equal((140, 90), WindowDiscoveryFilter.ComputeThumbnailSize(140, 90, 320, 180));
        Assert.Equal((0, 0), WindowDiscoveryFilter.ComputeThumbnailSize(0, 100, 320, 180));
        Assert.Equal((0, 0), WindowDiscoveryFilter.ComputeThumbnailSize(100, 100, 0, 180));
    }

    [Fact]
    public async Task MockWindowPickerService_ReturnsBgraMediaAndNullThumbnailWhenMinimized()
    {
        var ct = TestContext.Current.CancellationToken;
        var service = new MockWindowPickerService();
        var windows = await service.GetOpenWindowsAsync(ct);

        var live = Assert.Single(windows.Where(item => !item.IsMinimized), item => item.ProcessName == "Code");
        var minimized = Assert.Single(windows, item => item.IsMinimized);

        var liveThumb = await service.CaptureThumbnailAsync(live.Handle, ct: ct);
        Assert.NotNull(liveThumb);
        Assert.InRange(liveThumb.Width, 16, 320);
        Assert.InRange(liveThumb.Height, 16, 180);
        Assert.Equal(liveThumb.Stride * liveThumb.Height, liveThumb.BgraPixels.Length);

        var minimizedThumb = await service.CaptureThumbnailAsync(minimized.Handle, ct: ct);
        Assert.Null(minimizedThumb);

        var icon = await service.GetAppIconAsync(minimized.Handle, size: 32, ct: ct);
        Assert.NotNull(icon);
        Assert.Equal(32, icon.Width);
        Assert.Equal(32 * 32 * 4, icon.BgraPixels.Length);
    }

    [Fact]
    public void SessionCoordinator_WindowTargetIsLockedIntoDisclosureAndClearedOnCancelOrStop()
    {
        var store = new MockUiStateStore();
        store.SaveMockProviderCredential("example-provider-a");
        var coordinator = new MockSessionCoordinator(store);
        var target = new OpenWindowCandidate(0x4242, "Design Spec.md — VS Code", "Code", IsMinimized: false);

        var outcome = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.Equal(SessionPreflightOutcome.SourceSelectionRequired, outcome);

        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, target));
        Assert.Equal(target, coordinator.SelectedWindowTarget);
        Assert.Equal("Window · Design Spec.md — VS Code", coordinator.CurrentDisclosure!.SourceLabel);
        Assert.Contains("Window · Design Spec.md — VS Code", coordinator.CurrentDisclosure.Summary);

        coordinator.CancelDisclosure();
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Null(coordinator.SelectedWindowTarget);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.FullScreen, false, StartUtc.AddSeconds(5));
        Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
        Assert.Null(coordinator.SelectedWindowTarget);
        Assert.Equal("Windows Main monitor", coordinator.CurrentDisclosure!.SourceLabel);

        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(6));
        coordinator.BeginStopping(StartUtc.AddSeconds(16));
        coordinator.CompleteStopping();
        Assert.Null(coordinator.SelectedWindowTarget);
    }

    [Fact]
    public void HistoryAndSettings_PreserveCaptureKindOnlyWithoutPersistingWindowTitlesOrProcesses()
    {
        var historyPropertyNames = typeof(HistoryRecord).GetProperties().Select(p => p.Name).ToArray();
        Assert.DoesNotContain(historyPropertyNames, name => name.Contains("Window", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(historyPropertyNames, name => name.Contains("Process", StringComparison.OrdinalIgnoreCase));

        var settingsPropertyNames = typeof(AppSettings).GetProperties().Select(p => p.Name).ToArray();
        Assert.Contains(nameof(AppSettings.CaptureSource), settingsPropertyNames);
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("Window", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("Process", StringComparison.OrdinalIgnoreCase));
    }
}
