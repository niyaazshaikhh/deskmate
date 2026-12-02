using DeskMate.App;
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
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        var coordinator = new MockSessionCoordinator(store);
        var target = new OpenWindowCandidate(0x4242, "Design Spec.md — VS Code", "Code", IsMinimized: false, ProcessId: 4242);

        var outcome = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.Equal(SessionPreflightOutcome.SourceSelectionRequired, outcome);

        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, target));
        Assert.Equal(target, coordinator.SelectedWindowTarget);
        Assert.Equal("Window · Design Spec.md — VS Code", coordinator.CurrentDisclosure!.SourceLabel);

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
        Assert.Contains(nameof(AppSettings.FocusSharedWindowOnStart), settingsPropertyNames);
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("WindowTitle", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("WindowHandle", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("SelectedWindow", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(settingsPropertyNames, name => name.Contains("Process", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void PostSelectionFocusPolicy_ResolvesTargetWindowAccordingToPreference()
    {
        const nint selectedHandle = 0x1002;
        const nint workingHandle = 0x1001;

        Assert.Equal(selectedHandle, PostSelectionFocusPolicy.ResolveTargetHandle(true, selectedHandle, workingHandle));
        Assert.Equal(selectedHandle, PostSelectionFocusPolicy.ResolveTargetHandle(true, selectedHandle, null));
        Assert.Null(PostSelectionFocusPolicy.ResolveTargetHandle(true, nint.Zero, workingHandle));

        Assert.Equal(workingHandle, PostSelectionFocusPolicy.ResolveTargetHandle(false, selectedHandle, workingHandle));
        Assert.Null(PostSelectionFocusPolicy.ResolveTargetHandle(false, selectedHandle, null));
        Assert.Null(PostSelectionFocusPolicy.ResolveTargetHandle(false, selectedHandle, nint.Zero));
    }

    [Fact]
    public void ForegroundInspectionFilter_AndMockService_RejectOwnProcessAndDesktopShell_AndRecordFocusedHandle()
    {
        var baseline = new Win32WindowInspection(
            Handle: 0x3001,
            IsVisible: true,
            TitleLength: 10,
            Title: "Editor",
            IsCloaked: false,
            ExStyle: 0,
            OwnerHandle: nint.Zero,
            Width: 1280,
            Height: 720,
            IsMinimized: false,
            ProcessId: 5000,
            CurrentProcessId: 9000,
            ClassName: "Chrome_WidgetWin_1");

        Assert.True(WindowDiscoveryFilter.ShouldIncludeWindow(baseline));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ProcessId = 9000 }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "Progman" }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "WorkerW" }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "Shell_TrayWnd" }));
        Assert.False(WindowDiscoveryFilter.ShouldIncludeWindow(baseline with { ClassName = "Shell_SecondaryTrayWnd" }));

        var current = new OpenWindowCandidate(0x1001, "DeskMate.sln — Visual Studio Code", "Code", IsMinimized: false);
        var service = new MockWindowPickerService(currentForegroundWindow: current);
        Assert.Equal(current, service.GetCurrentForegroundWindow());
        Assert.True(service.TryFocusWindow(0x1004));
        Assert.False(service.TryFocusWindow(nint.Zero));
        Assert.False(service.TryFocusWindow(0x999999));
        Assert.Equal([0x1004], service.FocusedWindowHandles);
    }

    [Fact]
    public void CaptureScopeGuard_EnforcesSingleWindowIsolation_AndReleasesCleanly()
    {
        var guard = new CaptureScopeGuard();
        var now = DateTimeOffset.Parse("2026-12-02T10:00:00Z");

        Assert.False(guard.IsWindowLocked);
        Assert.Null(guard.CurrentLock);
        Assert.True(guard.IsAccessPermitted(0x1001, 4242));
        guard.EnsureEnumerationPermitted("EnumWindows");
        guard.EnsureWindowAccessPermitted(0x1001, 4242, "CaptureThumbnail");

        guard.LockToWindow(0x1001, 4242, now);

        Assert.True(guard.IsWindowLocked);
        Assert.Equal(new CaptureScopeLock(0x1001, 4242, now), guard.CurrentLock);
        Assert.True(guard.IsAccessPermitted(0x1001, 4242));
        Assert.False(guard.IsAccessPermitted(0x1002, 4242));
        Assert.False(guard.IsAccessPermitted(nint.Zero, 4242));
        Assert.False(guard.IsAccessPermitted(0x1001, 7777));
        Assert.False(guard.IsAccessPermitted(0x1001, 0));

        guard.EnsureWindowAccessPermitted(0x1001, 4242, "CaptureThumbnail");
        Assert.Throws<CaptureScopeViolationException>(() => guard.EnsureWindowAccessPermitted(0x1002, 4242, "CaptureThumbnail"));
        Assert.Throws<CaptureScopeViolationException>(() => guard.EnsureWindowAccessPermitted(nint.Zero, 4242, "GetAppIcon"));
        Assert.Throws<CaptureScopeViolationException>(() => guard.EnsureWindowAccessPermitted(0x1001, 7777, "CaptureThumbnail"));
        Assert.Throws<CaptureScopeViolationException>(() => guard.EnsureEnumerationPermitted("GetOpenWindows"));

        guard.ReleaseLock();
        Assert.False(guard.IsWindowLocked);
        Assert.Null(guard.CurrentLock);
        guard.EnsureEnumerationPermitted("EnumWindows");
        guard.EnsureWindowAccessPermitted(0x1002, 7777, "CaptureThumbnail");
    }

    [Fact]
    public async Task WindowPickerServices_BlockOtherWindowsAndEnumeration_WhenScopeGuardLocked()
    {
        var ct = TestContext.Current.CancellationToken;
        var now = DateTimeOffset.Parse("2026-12-02T10:05:00Z");
        var guard = new CaptureScopeGuard();
        var foreground = new OpenWindowCandidate(0x1001, "DeskMate.sln — Visual Studio Code", "Code", IsMinimized: false, ProcessId: 1001);
        var mockPicker = new MockWindowPickerService(currentForegroundWindow: foreground, scopeGuard: guard);

        Assert.NotNull(mockPicker.GetCurrentForegroundWindow());
        Assert.Equal(4, (await mockPicker.GetOpenWindowsAsync(ct)).Count);
        Assert.NotNull(await mockPicker.CaptureThumbnailAsync(0x1002, ct: ct));
        Assert.NotNull(await mockPicker.GetAppIconAsync(0x1002, ct: ct));
        Assert.True(mockPicker.TryFocusWindow(0x1002));

        guard.LockToWindow(0x1001, 1001, now);

        Assert.Null(mockPicker.GetCurrentForegroundWindow());
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => mockPicker.GetOpenWindowsAsync(ct));
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => mockPicker.CaptureThumbnailAsync(0x1002, ct: ct));
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => mockPicker.GetAppIconAsync(0x1002, ct: ct));
        Assert.False(mockPicker.TryFocusWindow(0x1002));

        Assert.NotNull(await mockPicker.CaptureThumbnailAsync(0x1001, ct: ct));
        Assert.NotNull(await mockPicker.GetAppIconAsync(0x1001, ct: ct));
        Assert.True(mockPicker.TryFocusWindow(0x1001));

        // The Windows picker also rejects requests before scheduling media work.
        if (OperatingSystem.IsWindows())
        {
            await AssertWindowsPickerEnforcesGuardAsync(guard, ct);
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static async Task AssertWindowsPickerEnforcesGuardAsync(CaptureScopeGuard guard, CancellationToken ct)
    {
        var windowsPicker = new WindowsWindowPickerService(guard);
        Assert.Null(windowsPicker.GetCurrentForegroundWindow());
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => windowsPicker.GetOpenWindowsAsync(ct));
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => windowsPicker.CaptureThumbnailAsync(0x1002, ct: ct));
        await Assert.ThrowsAsync<CaptureScopeViolationException>(() => windowsPicker.GetAppIconAsync(0x1002, ct: ct));
        Assert.False(windowsPicker.TryFocusWindow(0x1002));
        Assert.False(windowsPicker.ValidateWindowIntegrity(nint.Zero, 1001));
    }

    [Fact]
    public void SessionCoordinator_BindCaptureLockAcrossLifecycle_AndReleaseOnTerminationOrReselection()
    {
        var now = DateTimeOffset.Parse("2026-12-02T10:10:00Z");
        var store = new MockUiStateStore(NullUserPreferencesStore.Instance);
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        store.SelectModelFromModelPage("example-a-guided");

        var guard = new CaptureScopeGuard();
        var coordinator = new MockSessionCoordinator(store, guard);
        var target = new OpenWindowCandidate(0x2001, "Design Notes.md — Notepad", "notepad", IsMinimized: false, ProcessId: 8820);

        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: true, CaptureSource.Window, microphoneEnabled: false, now));
        Assert.False(guard.IsWindowLocked);

        coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false, target);
        Assert.Equal(SessionState.Disclosure, coordinator.State);
        Assert.False(guard.IsWindowLocked);

        coordinator.ConfirmDisclosure();
        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.True(guard.IsWindowLocked);
        Assert.Equal(0x2001, guard.CurrentLock!.LockedWindowHandle);
        Assert.Equal(8820, guard.CurrentLock.LockedProcessId);

        coordinator.CompleteMockConnection(now.AddSeconds(1));
        Assert.True(guard.IsWindowLocked);

        // Provider drop keeps the logical session and lock bound while interrupted.
        coordinator.Interrupt(SessionFailureCode.ProviderDisconnected, now.AddSeconds(5));
        Assert.True(guard.IsWindowLocked);

        // Initiating recovery source re-selection explicitly releases the lock so window enumeration can run.
        coordinator.BeginSourceReselection();
        Assert.Equal(SessionState.ReselectingSource, coordinator.State);
        Assert.False(guard.IsWindowLocked);

        coordinator.CancelSourceSelection();
        coordinator.BeginStopping(now.AddSeconds(6));
        coordinator.CompleteStopping();
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.False(guard.IsWindowLocked);

        // Connection cancellation, disclosure cancellation, failure, and FullScreen never leave an active lock.
        coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: true, CaptureSource.Window, microphoneEnabled: false, now.AddSeconds(10));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false, target));
        Assert.True(guard.IsWindowLocked);
        coordinator.CancelConnecting();
        Assert.False(guard.IsWindowLocked);

        coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: true, CaptureSource.FullScreen, microphoneEnabled: false, now.AddSeconds(12));
        Assert.False(coordinator.ChooseSource(CaptureSource.FullScreen, false));
        coordinator.CompleteMockConnection(now.AddSeconds(13));
        Assert.False(guard.IsWindowLocked);
        coordinator.BeginStopping(now.AddSeconds(14));
        coordinator.CompleteStopping();
        Assert.False(guard.IsWindowLocked);
    }

    [Fact]
    public void SessionCoordinator_RecoveryToDifferentWindowReusesAcknowledgementAndLocksNewTarget()
    {
        var coordinator = new MockSessionCoordinator();
        var now = DateTimeOffset.UtcNow;
        var initialWindow = new OpenWindowCandidate(0x3001, "Initial", "editor", false, ProcessId: 42);
        var replacementWindow = new OpenWindowCandidate(0x3002, "Replacement", "browser", false, ProcessId: 43);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, now);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, initialWindow));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(now);
        coordinator.Interrupt(SessionFailureCode.CaptureSourceLost, now.AddSeconds(5));
        coordinator.BeginSourceReselection();

        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false, replacementWindow));
        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.Equal(replacementWindow.Handle, coordinator.CaptureScopeGuard.CurrentLock!.LockedWindowHandle);
        Assert.Equal(replacementWindow.ProcessId, coordinator.CaptureScopeGuard.CurrentLock.LockedProcessId);
        Assert.False(coordinator.ActiveTimeIsRunning);
    }

    [Fact]
    public void SessionCoordinator_ValidateLockedWindowIntegrity_TriggersCaptureLossWithoutFallback()
    {
        var now = DateTimeOffset.Parse("2026-12-02T10:20:00Z");
        var store = new MockUiStateStore(NullUserPreferencesStore.Instance);
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        store.SelectModelFromModelPage("example-a-guided");

        var guard = new CaptureScopeGuard();
        var liveCandidates = new List<OpenWindowCandidate>
        {
            new(0x3001, "Main Browser — Firefox", "firefox", IsMinimized: false, ProcessId: 5150),
            new(0x3002, "Secondary Editor", "Code", IsMinimized: false, ProcessId: 6160)
        };
        var picker = new MockWindowPickerService(() => liveCandidates, TimeSpan.Zero, scopeGuard: guard);
        var coordinator = new MockSessionCoordinator(store, guard);

        coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: true, CaptureSource.Window, microphoneEnabled: false, now);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false, liveCandidates[0]));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(now.AddSeconds(1));

        Assert.True(coordinator.ValidateLockedWindowIntegrity(picker.ValidateWindowIntegrity, now.AddSeconds(2)));
        Assert.True(guard.IsWindowLocked);

        // Simulate handle reuse under a different PID.
        liveCandidates[0] = liveCandidates[0] with { ProcessId = 9999 };
        Assert.False(coordinator.ValidateLockedWindowIntegrity(picker.ValidateWindowIntegrity, now.AddSeconds(3)));
        Assert.False(guard.IsWindowLocked);
        Assert.Null(coordinator.SelectedWindowTarget);
        Assert.Equal(CaptureSource.Window, coordinator.SelectedSource);
        Assert.Equal(SessionState.Interrupted, coordinator.State);
        Assert.Equal(SessionFailureCode.CaptureSourceLost, coordinator.Failure);

        // Verify initial-connection window disappearance returns to Idle with CaptureSourceLost and zero fallback.
        coordinator.BeginStopping(now.AddSeconds(4));
        coordinator.CompleteStopping();
        coordinator.ClearIdleFailure();

        liveCandidates[0] = new OpenWindowCandidate(0x3001, "Main Browser — Firefox", "firefox", IsMinimized: false, ProcessId: 5150);
        coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: true, CaptureSource.Window, microphoneEnabled: false, now.AddSeconds(5));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false, liveCandidates[0]));
        Assert.True(guard.IsWindowLocked);

        liveCandidates.RemoveAt(0);
        Assert.False(coordinator.ValidateLockedWindowIntegrity(picker.ValidateWindowIntegrity, now.AddSeconds(6)));
        Assert.False(guard.IsWindowLocked);
        Assert.Null(coordinator.SelectedWindowTarget);
        Assert.Equal(CaptureSource.Window, coordinator.SelectedSource);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(SessionFailureCode.CaptureSourceLost, coordinator.Failure);
    }
}
