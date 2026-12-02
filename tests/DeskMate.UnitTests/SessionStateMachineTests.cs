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
            new(SessionState.Preflight, SessionState.Idle),
            new(SessionState.Preflight, SessionState.Stopping),
            new(SessionState.SelectingSource, SessionState.Disclosure),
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
    public void FirstUseRequiresFullDisclosureAndAcknowledgesOnlyAfterConfirmation()
    {
        var coordinator = CreateAtSourceSelection();

        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        Assert.Equal(SessionState.Disclosure, coordinator.State);
        Assert.Equal("Example Provider A", coordinator.CurrentDisclosure?.ProviderName);
        Assert.Equal("Unverified", coordinator.CurrentDisclosure?.TierStatus);
        Assert.False(coordinator.CurrentDisclosure?.MicrophoneEnabled);

        coordinator.CancelDisclosure();
        Assert.Equal(SessionState.Idle, coordinator.State);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(1));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();
        Assert.Equal(SessionState.Connecting, coordinator.State);
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(2));
        coordinator.BeginStopping(StartUtc.AddSeconds(12));
        coordinator.CompleteStopping();

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(20));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(SessionState.Disclosure, coordinator.State);
    }

    [Fact]
    public void SavingProviderMockApiKey_InvalidatesOnlyThatProvidersDisclosureAcknowledgement()
    {
        var coordinator = CreateAtSourceSelection();

        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        _ = coordinator.BeginPreflight("example-b-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(3));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(4));
        coordinator.BeginStopping(StartUtc.AddSeconds(5));
        coordinator.CompleteStopping();

        MockSessionCoordinator.NotifyProviderCredentialSaved("example-provider-a");

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(6));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.CancelDisclosure();

        _ = coordinator.BeginPreflight("example-b-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(7));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
    }

    [Fact]
    public void RemovingProviderMockApiKey_InvalidatesOnlyThatProvidersDisclosureAcknowledgement()
    {
        var coordinator = CreateAtSourceSelection();

        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        _ = coordinator.BeginPreflight("example-b-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(3));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(4));
        coordinator.BeginStopping(StartUtc.AddSeconds(5));
        coordinator.CompleteStopping();

        MockSessionCoordinator.NotifyProviderCredentialRemoved("example-provider-b");

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(6));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
        coordinator.CancelDisclosure();

        _ = coordinator.BeginPreflight("example-b-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(7));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, microphoneEnabled: false));
    }

    [Fact]
    public void StoreCredentialReplaceAndRemove_InvalidateTargetDisclosureAndTriggerPreflightSetup()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        store.SaveMockProviderCredential("example-provider-a");
        store.SaveMockProviderCredential("example-provider-b");

        var coordinator = new MockSessionCoordinator(store);

        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(3)));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(4));
        coordinator.BeginStopping(StartUtc.AddSeconds(5));
        coordinator.CompleteStopping();

        store.SaveMockProviderCredential("example-provider-a");

        _ = coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc.AddSeconds(6));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.CancelDisclosure();

        _ = coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(7));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.CancelDisclosure();

        Assert.True(store.RemoveMockProviderCredential("example-provider-b"));
        Assert.Equal(
            SessionPreflightOutcome.ApiSetupRequired,
            coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(8)));
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(SessionFailureCode.CredentialRequired, coordinator.Failure);

        store.SaveMockProviderCredential("example-provider-b");
        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(9)));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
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
    public void ActiveTimeTracker_RejectsNonUtcOrBackwardsTimestamps()
    {
        var clock = new ActiveTimeTracker();
        Assert.Throws<ArgumentException>(() => clock.Start(StartUtc.ToOffset(TimeSpan.FromHours(2))));
        clock.Start(StartUtc);
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.Pause(StartUtc.AddSeconds(-1)));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.ElapsedAt(StartUtc.AddSeconds(-1)));
    }

    [Fact]
    public void SavingOrEditingCredential_IncrementsSingleRevisionOnceAndInvalidatesWithoutDrift()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        var coordinator = new MockSessionCoordinator();
        coordinator.BindStateStore(store);

        var initialSave = store.SaveMockProviderCredential("example-provider-a");
        MockSessionCoordinator.NotifyProviderCredentialSaved("example-provider-a");

        Assert.Equal(1, initialSave.Revision);
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-a"));

        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(1, coordinator.CurrentDisclosure!.CredentialRevision);
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        // Repeat session reuses prior disclosure acknowledgement at revision 1.
        _ = coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc.AddSeconds(3));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(1, coordinator.CurrentDisclosure!.CredentialRevision);
        coordinator.CancelDisclosure();

        // Editing/replacing increments once (1 -> 2) even alongside legacy static notifications and forces full disclosure.
        var editedSave = store.SaveMockProviderCredential("example-provider-a");
        MockSessionCoordinator.NotifyProviderCredentialSaved("example-provider-a");

        Assert.Equal(2, editedSave.Revision);
        Assert.Equal(2, store.GetProviderCredentialRevision("example-provider-a"));
        Assert.Equal(0, store.GetProviderCredentialRevision("example-provider-b"));

        _ = coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc.AddSeconds(4));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(store.GetProviderCredentialRevision("example-provider-a"), coordinator.CurrentDisclosure!.CredentialRevision);
        Assert.Equal(2, coordinator.CurrentDisclosure!.CredentialRevision);
    }

    [Fact]
    public void RemovingCredential_InvalidatesDisclosureCleanlyWithoutStateDrift()
    {
        var store = new DeskMate.Application.MockUiStateStore();
        store.SaveMockProviderCredential("example-provider-a");
        store.SaveMockProviderCredential("example-provider-b");
        var coordinator = new MockSessionCoordinator(store);

        _ = coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        _ = coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(3));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(4));
        coordinator.BeginStopping(StartUtc.AddSeconds(5));
        coordinator.CompleteStopping();

        Assert.True(store.RemoveMockProviderCredential("example-provider-a"));
        MockSessionCoordinator.NotifyProviderCredentialRemoved("example-provider-a");

        Assert.False(store.HasConfiguredCredential("example-provider-a"));
        Assert.Equal(2, store.GetProviderCredentialRevision("example-provider-a"));
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-b"));

        Assert.Equal(
            SessionPreflightOutcome.ApiSetupRequired,
            coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc.AddSeconds(6)));
        Assert.Equal(SessionFailureCode.CredentialRequired, coordinator.Failure);

        // Unrelated provider retains its revision and repeat-use summary.
        _ = coordinator.BeginPreflight("example-b-guided", store.HasConfiguredCredential("example-provider-b"), CaptureSource.Window, false, StartUtc.AddSeconds(7));
        Assert.False(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(1, coordinator.CurrentDisclosure!.CredentialRevision);
        coordinator.CancelDisclosure();

        // Re-adding provider-a advances store revision cleanly (2 -> 3) and requires full disclosure with zero drift.
        store.SaveMockProviderCredential("example-provider-a");
        MockSessionCoordinator.NotifyProviderCredentialSaved("example-provider-a");
        Assert.Equal(3, store.GetProviderCredentialRevision("example-provider-a"));

        Assert.Equal(
            SessionPreflightOutcome.SourceSelectionRequired,
            coordinator.BeginPreflight("example-a-guided", store.HasConfiguredCredential("example-provider-a"), CaptureSource.Window, false, StartUtc.AddSeconds(8)));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(store.GetProviderCredentialRevision("example-provider-a"), coordinator.CurrentDisclosure!.CredentialRevision);
        Assert.Equal(3, coordinator.CurrentDisclosure!.CredentialRevision);
    }

    [Fact]
    public void BindRevisionSource_ReadsRevisionsDirectlyFromCustomSource()
    {
        var source = new FakeRevisionSource();
        var coordinator = new MockSessionCoordinator(source);

        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc);
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(42, coordinator.CurrentDisclosure!.CredentialRevision);
        coordinator.ConfirmDisclosure();
        coordinator.CompleteMockConnection(StartUtc.AddSeconds(1));
        coordinator.BeginStopping(StartUtc.AddSeconds(2));
        coordinator.CompleteStopping();

        source.Revision = 43;
        _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, StartUtc.AddSeconds(3));
        Assert.True(coordinator.ChooseSource(CaptureSource.Window, false));
        Assert.Equal(43, coordinator.CurrentDisclosure!.CredentialRevision);
    }

    private sealed class FakeRevisionSource : DeskMate.Application.ICredentialRevisionSource
    {
        public long Revision { get; set; } = 42;
        public long GetProviderCredentialRevision(string? providerId) => Revision;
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
