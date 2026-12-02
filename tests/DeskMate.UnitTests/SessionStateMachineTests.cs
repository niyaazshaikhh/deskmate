using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class SessionStateMachineTests
{
    private static readonly DateTimeOffset StartUtc = new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TransitionRules_AllowOnlyTheCompleteDocumentedTransitionSet()
    {
        var expected = new HashSet<SessionStateTransition>
        {
            new(SessionState.Idle, SessionState.Preflight),
            new(SessionState.Preflight, SessionState.SelectingSource),
            new(SessionState.Preflight, SessionState.Disclosure),
            new(SessionState.Preflight, SessionState.Connecting),
            new(SessionState.Preflight, SessionState.Idle),
            new(SessionState.Preflight, SessionState.Stopping),
            new(SessionState.SelectingSource, SessionState.Disclosure),
            new(SessionState.SelectingSource, SessionState.Connecting),
            new(SessionState.SelectingSource, SessionState.Idle),
            new(SessionState.SelectingSource, SessionState.Stopping),
            new(SessionState.Disclosure, SessionState.Connecting),
            new(SessionState.Disclosure, SessionState.Idle),
            new(SessionState.Disclosure, SessionState.Interrupted),
            new(SessionState.Disclosure, SessionState.Stopping),
            new(SessionState.Connecting, SessionState.Active),
            new(SessionState.Connecting, SessionState.Idle),
            new(SessionState.Connecting, SessionState.Interrupted),
            new(SessionState.Connecting, SessionState.Stopping),
            new(SessionState.Active, SessionState.Interrupted),
            new(SessionState.Active, SessionState.Stopping),
            new(SessionState.Interrupted, SessionState.Connecting),
            new(SessionState.Interrupted, SessionState.ReselectingSource),
            new(SessionState.Interrupted, SessionState.Stopping),
            new(SessionState.ReselectingSource, SessionState.Disclosure),
            new(SessionState.ReselectingSource, SessionState.Connecting),
            new(SessionState.ReselectingSource, SessionState.Interrupted),
            new(SessionState.ReselectingSource, SessionState.Stopping),
            new(SessionState.Stopping, SessionState.Idle)
        };

        var states = Enum.GetValues<SessionState>();
        foreach (var from in states)
        {
            foreach (var to in states)
            {
                Assert.Equal(expected.Contains(new SessionStateTransition(from, to)), SessionTransitionRules.CanTransition(from, to));
            }
        }

        Assert.Equal(expected, SessionTransitionRules.AllLegalTransitions);
    }

    [Fact]
    public void EnsureTransition_RejectsIllegalTransitions()
    {
        Assert.Throws<InvalidOperationException>(() => SessionTransitionRules.EnsureTransition(SessionState.Idle, SessionState.Active));
        Assert.Throws<InvalidOperationException>(() => SessionTransitionRules.EnsureTransition(SessionState.Active, SessionState.SelectingSource));
        Assert.Throws<InvalidOperationException>(() => SessionTransitionRules.EnsureTransition(SessionState.Stopping, SessionState.Active));
    }

    [Fact]
    public void MissingCredential_ReturnsToIdleAndRequestsSettingsSetup()
    {
        var coordinator = new MockSessionCoordinator();

        var outcome = coordinator.BeginPreflight("example-a-guided", mockCredentialAvailable: false, CaptureSource.Window, microphoneEnabled: false, StartUtc);

        Assert.Equal(SessionPreflightOutcome.ApiSetupRequired, outcome);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(SessionFailureCode.CredentialRequired, coordinator.Failure);
        Assert.False(coordinator.HasActiveSession);
    }

    [Fact]
    public void Preflight_RejectsNonUtcTimestamp()
    {
        var coordinator = new MockSessionCoordinator();

        Assert.Throws<ArgumentException>(() => coordinator.BeginPreflight(
            "example-a-guided",
            mockCredentialAvailable: true,
            CaptureSource.Window,
            microphoneEnabled: false,
            StartUtc.ToOffset(TimeSpan.FromHours(2))));

        Assert.Equal(SessionState.Idle, coordinator.State);
    }

    [Fact]
    public void ModelMustBeSelectedWhenCredentialIsAvailable()
    {
        var coordinator = new MockSessionCoordinator();

        var outcome = coordinator.BeginPreflight(null, mockCredentialAvailable: true, CaptureSource.Window, microphoneEnabled: false, StartUtc);

        Assert.Equal(SessionPreflightOutcome.ModelSelectionRequired, outcome);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(SessionFailureCode.ModelRequired, coordinator.Failure);
    }

    [Fact]
    public void FirstUseAcknowledgesOnlyAfterConfirmation()
    {
        using var store = new MockUiStateStore();
        var coordinator = new MockSessionCoordinator(store);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        Assert.Equal(SessionState.Disclosure, coordinator.State);
        Assert.Equal("Example Provider A", coordinator.CurrentDisclosure?.ProviderName);
        Assert.Equal("Unverified", coordinator.CurrentDisclosure?.TierStatus);
        Assert.False(coordinator.CurrentDisclosure?.MicrophoneEnabled);
        Assert.False(store.HasAcknowledgedModelDisclosure("example-a-guided"));

        coordinator.CancelDisclosure();
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.False(store.HasAcknowledgedModelDisclosure("example-a-guided"));

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();

        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.True(store.HasAcknowledgedModelDisclosure("EXAMPLE-A-GUIDED"));
    }

    [Theory]
    [InlineData(CaptureSource.Window, SessionState.SelectingSource)]
    [InlineData(CaptureSource.FullScreen, SessionState.Preflight)]
    public void AcknowledgedModelSkipsDisclosureAndLocksOnlyItsSelectedWindow(
        CaptureSource source,
        SessionState expectedBeforeSource)
    {
        using var store = new MockUiStateStore();
        var coordinator = new MockSessionCoordinator(store);
        var guard = coordinator.CaptureScopeGuard;
        var firstWindow = new OpenWindowCandidate(0x1001, "First window", "editor", false, ProcessId: 42);
        var secondWindow = new OpenWindowCandidate(0x1002, "Second window", "browser", false, ProcessId: 43);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, firstWindow));
        coordinator.ConfirmDisclosure();
        coordinator.CancelConnecting();

        _ = coordinator.BeginPreflight("example-a-guided", true, source, false, StartUtc.AddSeconds(1));
        Assert.Equal(expectedBeforeSource, coordinator.State);
        OpenWindowCandidate? focused = null;
        Assert.False(coordinator.ChooseSource(source, false, secondWindow, selectedWindow =>
        {
            Assert.False(guard.IsWindowLocked);
            focused = selectedWindow;
        }));

        Assert.Equal(SessionState.Connecting, coordinator.State);
        if (source == CaptureSource.Window)
        {
            Assert.Same(secondWindow, focused);
            Assert.Equal(secondWindow.Handle, guard.CurrentLock!.LockedWindowHandle);
            Assert.Equal(secondWindow.ProcessId, guard.CurrentLock.LockedProcessId);
        }
        else
        {
            Assert.Null(focused);
            Assert.Null(coordinator.SelectedWindowTarget);
            Assert.False(guard.IsWindowLocked);
        }
    }

    [Fact]
    public void StandaloneCoordinatorRemembersEachModelIndependently()
    {
        var coordinator = new MockSessionCoordinator();
        foreach (var modelId in new[] { "example-a-guided", "example-b-guided" })
        {
            _ = coordinator.BeginPreflight(modelId, true, CaptureSource.FullScreen, false, StartUtc);
            Assert.True(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            Assert.Equal(SessionState.Disclosure, coordinator.State);
            coordinator.ConfirmDisclosure();
            coordinator.CancelConnecting();

            _ = coordinator.BeginPreflight(modelId, true, CaptureSource.FullScreen, false, StartUtc);
            Assert.False(coordinator.ChooseSource(CaptureSource.FullScreen, false));
            Assert.Equal(SessionState.Connecting, coordinator.State);
            coordinator.CancelConnecting();
        }
    }

    [Fact]
    public void ConnectionFailureBeforeActive_ReturnsToIdleWithoutStartingTimer()
    {
        var coordinator = CreateAtSourceSelection();
        _ = coordinator.ChooseSource(CaptureSource.Window, false);
        coordinator.ConfirmDisclosure();
        coordinator.FailConnection();

        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(SessionFailureCode.ConnectionFailed, coordinator.Failure);
        Assert.False(coordinator.HasActiveSession);
        Assert.Equal(TimeSpan.Zero, coordinator.ActiveElapsed(StartUtc.AddMinutes(1)));
    }

    [Fact]
    public void ActiveTime_PausesOnInterruptionAndResumesOnlyAfterSuccessfulRetry()
    {
        var coordinator = CreateActiveSession(StartUtc);
        coordinator.Interrupt(SessionFailureCode.ProviderDisconnected, StartUtc.AddSeconds(10));

        Assert.Equal(SessionState.Interrupted, coordinator.State);
        Assert.Equal(TimeSpan.FromSeconds(10), coordinator.ActiveElapsed(StartUtc.AddSeconds(40)));

        coordinator.RetryAndResume();
        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.Equal(TimeSpan.FromSeconds(10), coordinator.ActiveElapsed(StartUtc.AddSeconds(59)));
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(60));

        Assert.Equal(SessionState.Active, coordinator.State);
        Assert.Equal(TimeSpan.FromSeconds(15), coordinator.ActiveElapsed(StartUtc.AddSeconds(65)));
    }

    [Fact]
    public void CancelledRecoverySourceSelection_PreservesInterruptedStateAndPausedTime()
    {
        var coordinator = CreateActiveSession(StartUtc);
        coordinator.Interrupt(SessionFailureCode.CaptureSourceLost, StartUtc.AddSeconds(8));
        coordinator.BeginSourceReselection();
        coordinator.CancelSourceSelection();

        Assert.Equal(SessionState.Interrupted, coordinator.State);
        Assert.Equal(SessionFailureCode.RecoveryCancelled, coordinator.Failure);
        Assert.Equal(TimeSpan.FromSeconds(8), coordinator.ActiveElapsed(StartUtc.AddMinutes(2)));
        Assert.False(coordinator.ActiveTimeIsRunning);
    }

    [Fact]
    public void FailedRetry_ReturnsToInterruptedAndKeepsActiveTimePaused()
    {
        var coordinator = CreateActiveSession(StartUtc);
        coordinator.Interrupt(SessionFailureCode.ProviderDisconnected, StartUtc.AddSeconds(9));
        coordinator.RetryAndResume();
        coordinator.FailConnection();

        Assert.Equal(SessionState.Interrupted, coordinator.State);
        Assert.Equal(SessionFailureCode.ConnectionFailed, coordinator.Failure);
        Assert.Equal(TimeSpan.FromSeconds(9), coordinator.ActiveElapsed(StartUtc.AddMinutes(1)));
        Assert.False(coordinator.ActiveTimeIsRunning);
    }

    [Fact]
    public void SourceAndPermissionFailuresUseIdleInitiallyAndInterruptedDuringRecovery()
    {
        var initial = CreateAtSourceSelection();
        initial.FailSource(SessionFailureCode.PermissionDenied);
        Assert.Equal(SessionState.Idle, initial.State);
        Assert.Equal(SessionFailureCode.PermissionDenied, initial.Failure);

        var recovery = CreateActiveSession(StartUtc);
        recovery.Interrupt(SessionFailureCode.CaptureSourceLost, StartUtc.AddSeconds(5));
        recovery.BeginSourceReselection();
        recovery.FailSource(SessionFailureCode.SourceUnavailable);
        Assert.Equal(SessionState.Interrupted, recovery.State);
        Assert.Equal(TimeSpan.FromSeconds(5), recovery.ActiveElapsed(StartUtc.AddMinutes(1)));
    }

    [Fact]
    public void DeterministicRecoveryPreviewsStayInterruptedWithPausedTime()
    {
        var failedResume = new MockSessionCoordinator();
        failedResume.PreviewFailedResume("example-a-guided", CaptureSource.Window, false, StartUtc.AddMinutes(1));
        Assert.Equal(SessionState.Interrupted, failedResume.State);
        Assert.Equal(SessionFailureCode.ConnectionFailed, failedResume.Failure);
        Assert.False(failedResume.ActiveTimeIsRunning);

        var failedSource = new MockSessionCoordinator();
        failedSource.PreviewRecoverySourceFailure("example-a-guided", CaptureSource.Window, false, SessionFailureCode.SourceUnavailable, StartUtc.AddMinutes(1));
        Assert.Equal(SessionState.Interrupted, failedSource.State);
        Assert.Equal(SessionFailureCode.SourceUnavailable, failedSource.Failure);
        Assert.False(failedSource.ActiveTimeIsRunning);
    }

    [Fact]
    public void StoppingTransitionsThroughStoppingAndResetsActiveClock()
    {
        var coordinator = CreateActiveSession(StartUtc);
        coordinator.BeginStopping(StartUtc.AddSeconds(12));

        Assert.Equal(SessionState.Stopping, coordinator.State);
        Assert.Equal(TimeSpan.FromSeconds(12), coordinator.ActiveElapsed(StartUtc.AddSeconds(25)));

        coordinator.CompleteStopping();
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(TimeSpan.Zero, coordinator.ActiveElapsed(StartUtc.AddSeconds(30)));
    }

    [Fact]
    public void ActiveTimeTracker_ClampsBackwardsTimestampsAndRejectsNonUtc()
    {
        var clock = new ActiveTimeTracker();
        Assert.Throws<ArgumentException>(() => clock.Start(StartUtc.ToOffset(TimeSpan.FromHours(2))));
        clock.Start(StartUtc);
        Assert.Equal(TimeSpan.Zero, clock.ElapsedAt(StartUtc.AddSeconds(-1)));
        Assert.Equal(TimeSpan.Zero, clock.Pause(StartUtc.AddSeconds(-1)));
        clock.Resume(StartUtc.AddSeconds(-2));
        Assert.Equal(TimeSpan.FromSeconds(5), clock.ElapsedAt(StartUtc.AddSeconds(3)));
        Assert.Equal(TimeSpan.FromSeconds(5), clock.ElapsedAt(StartUtc.AddSeconds(1)));
        Assert.Equal(TimeSpan.FromSeconds(5), clock.Pause(StartUtc.AddSeconds(-3)));
        clock.Resume(StartUtc.AddSeconds(-3));
        Assert.Equal(TimeSpan.FromSeconds(7), clock.ElapsedAt(StartUtc.AddSeconds(-1)));
    }

    [Fact]
    public void PreviewConnectingDoesNotWriteOrResetAcknowledgements()
    {
        using var store = new MockUiStateStore();
        store.MarkModelDisclosureAcknowledged("example-b-guided");
        var coordinator = new MockSessionCoordinator(store);

        coordinator.PreviewConnecting("example-a-guided", CaptureSource.FullScreen, false, StartUtc);
        coordinator.ResetPreview(StartUtc);

        Assert.False(store.HasAcknowledgedModelDisclosure("example-a-guided"));
        Assert.True(store.HasAcknowledgedModelDisclosure("example-b-guided"));
    }

    private static MockSessionCoordinator CreateAtSourceSelection()
    {
        var coordinator = new MockSessionCoordinator();
        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc));
        Assert.Equal(SessionState.SelectingSource, coordinator.State);
        return coordinator;
    }

    private static MockSessionCoordinator CreateActiveSession(DateTimeOffset nowUtc)
    {
        var coordinator = new MockSessionCoordinator();
        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, nowUtc));
        _ = coordinator.ChooseSource(CaptureSource.Window, false);
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(nowUtc);
        return coordinator;
    }
}
