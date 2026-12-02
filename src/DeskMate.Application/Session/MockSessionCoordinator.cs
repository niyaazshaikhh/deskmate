using DeskMate.Application.Capture;
using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Session;

public enum SessionPreflightOutcome
{
    SourceSelectionRequired,
    ModelSelectionRequired,
    ApiSetupRequired
}

public sealed record ProviderDisclosureContext(
    string ProviderId,
    string ProviderName,
    string ModelId,
    string ModelName,
    CaptureSource Source,
    bool MicrophoneEnabled,
    string TierStatus,
    string TermsUrl,
    long CredentialRevision,
    string PolicyContextVersion,
    OpenWindowCandidate? WindowTarget = null)
{
    public string AcknowledgementKey => $"{ProviderId}|{ModelId}|{PolicyContextVersion}|{CredentialRevision}";

    public string SourceLabel => Source switch
    {
        CaptureSource.Window => WindowTarget is not null && !string.IsNullOrWhiteSpace(WindowTarget.Title)
            ? $"Window · {WindowTarget.Title}"
            : "Window",
        CaptureSource.FullScreen => "Windows Main monitor",
        _ => "Unknown source"
    };

    public string Summary =>
        $"Sending to {ProviderName} · {ModelName} · {SourceLabel} · Microphone {(MicrophoneEnabled ? "On" : "Off")}.";
}

/// <summary>
/// UI-only session coordinator. It owns legal transitions and a mock active-time clock, but never
/// connects a provider, requests OS access, or captures content.
/// </summary>
public sealed class MockSessionCoordinator
{
    private const string MockPolicyContextVersion = "mock-policy-v1";
    private static readonly object UnboundCoordinatorsSync = new();
    private static readonly List<WeakReference<MockSessionCoordinator>> UnboundCoordinators = [];
    private readonly ActiveTimeTracker _activeTime = new();
    private readonly object _acknowledgementSync = new();
    private readonly HashSet<string> _acknowledgedContexts = new(StringComparer.Ordinal);
    private readonly ICaptureScopeGuard _captureScopeGuard;
    private ICredentialRevisionSource? _revisionSource;
    private IInstalledCatalogSource? _catalogSource;
    private bool _registeredAsUnbound;
    private bool _recoveryFlow;
    private bool _hasBeenActive;

    public MockSessionCoordinator() : this((ICredentialRevisionSource?)null, null, null)
    {
    }

    public MockSessionCoordinator(MockUiStateStore? stateStore, ICaptureScopeGuard? captureScopeGuard = null)
        : this((ICredentialRevisionSource?)stateStore, stateStore, captureScopeGuard)
    {
    }

    public MockSessionCoordinator(
        ICredentialRevisionSource? revisionSource,
        IInstalledCatalogSource? catalogSource = null,
        ICaptureScopeGuard? captureScopeGuard = null)
    {
        _captureScopeGuard = captureScopeGuard ?? new CaptureScopeGuard();
        _revisionSource = revisionSource;
        _catalogSource = catalogSource ?? revisionSource as IInstalledCatalogSource;
        if (revisionSource is null)
        {
            RegisterUnbound(this);
        }
    }

    /// <summary>Gets the single-window capture scope guard bound to this session coordinator.</summary>
    public ICaptureScopeGuard CaptureScopeGuard => _captureScopeGuard;

    public void BindStateStore(MockUiStateStore stateStore)
    {
        ArgumentNullException.ThrowIfNull(stateStore);
        BindRevisionSource(stateStore);
        _catalogSource = stateStore;
    }

    public void BindRevisionSource(ICredentialRevisionSource revisionSource) =>
        _revisionSource = revisionSource ?? throw new ArgumentNullException(nameof(revisionSource));

    public SessionState State { get; private set; } = SessionState.Idle;
    public SessionFailureCode? Failure { get; private set; }
    public string? Notice { get; private set; }
    public string? SelectedModelId { get; private set; }
    public CaptureSource SelectedSource { get; private set; } = CaptureSource.Window;
    public OpenWindowCandidate? SelectedWindowTarget { get; private set; }
    public bool MicrophoneEnabled { get; private set; }
    public ProviderDisclosureContext? CurrentDisclosure { get; private set; }

    public bool RequiresFullDisclosure
    {
        get
        {
            var current = CurrentDisclosure;
            if (current is null)
            {
                return false;
            }

            lock (_acknowledgementSync)
            {
                return !_acknowledgedContexts.Contains(current.AcknowledgementKey);
            }
        }
    }

    public bool HasActiveSession => _hasBeenActive && State is (
        SessionState.Active or SessionState.Interrupted or SessionState.ReselectingSource or
        SessionState.Disclosure or SessionState.Connecting or SessionState.Stopping);
    public bool ActiveTimeIsRunning => _activeTime.IsRunning;
    public TimeSpan ActiveElapsed(DateTimeOffset nowUtc) => _activeTime.ElapsedAt(nowUtc);

    /// <summary>
    /// Invalidates prior disclosure acknowledgements for unbound standalone coordinators after a provider mock key is saved.
    /// Coordinators bound to an <see cref="ICredentialRevisionSource"/> read revisions directly from that source without double-incrementing.
    /// </summary>
    public static void NotifyProviderCredentialSaved(string? providerId) =>
        InvalidateUnboundCoordinatorAcknowledgements(providerId);

    /// <summary>
    /// Invalidates prior disclosure acknowledgements for unbound standalone coordinators after a provider mock key is removed.
    /// Coordinators bound to an <see cref="ICredentialRevisionSource"/> read revisions directly from that source without double-incrementing.
    /// </summary>
    public static void NotifyProviderCredentialRemoved(string? providerId) =>
        InvalidateUnboundCoordinatorAcknowledgements(providerId);

    private static void RegisterUnbound(MockSessionCoordinator coordinator)
    {
        lock (UnboundCoordinatorsSync)
        {
            if (coordinator._registeredAsUnbound)
            {
                return;
            }

            coordinator._registeredAsUnbound = true;
            UnboundCoordinators.Add(new WeakReference<MockSessionCoordinator>(coordinator));
        }
    }

    private static void InvalidateUnboundCoordinatorAcknowledgements(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        List<MockSessionCoordinator> targets;
        lock (UnboundCoordinatorsSync)
        {
            targets = new List<MockSessionCoordinator>(UnboundCoordinators.Count);
            for (var i = UnboundCoordinators.Count - 1; i >= 0; i--)
            {
                if (!UnboundCoordinators[i].TryGetTarget(out var coordinator) || coordinator._revisionSource is not null)
                {
                    UnboundCoordinators.RemoveAt(i);
                    continue;
                }

                targets.Add(coordinator);
            }
        }

        foreach (var coordinator in targets)
        {
            coordinator.InvalidateProviderAcknowledgements(providerId);
        }
    }

    private void InvalidateProviderAcknowledgements(string providerId)
    {
        lock (_acknowledgementSync)
        {
            if (_revisionSource is not null)
            {
                return;
            }

            var prefix = providerId + "|";
            _acknowledgedContexts.RemoveWhere(key => key.StartsWith(prefix, StringComparison.Ordinal));
        }
    }

    public SessionPreflightOutcome BeginPreflight(
        string? modelId,
        bool mockCredentialAvailable,
        CaptureSource source,
        bool microphoneEnabled,
        DateTimeOffset nowUtc)
    {
        EnsureState(SessionState.Idle);
        EnsureUtc(nowUtc, nameof(nowUtc));
        Failure = null;
        Notice = null;
        CurrentDisclosure = null;
        SelectedWindowTarget = null;
        SelectedModelId = modelId;
        SelectedSource = source;
        MicrophoneEnabled = microphoneEnabled;
        _recoveryFlow = false;
        TransitionTo(SessionState.Preflight);

        // A missing credential must keep a new attempt in Home/Idle and route to API setup.
        if (!mockCredentialAvailable)
        {
            Failure = SessionFailureCode.CredentialRequired;
            TransitionTo(SessionState.Idle);
            return SessionPreflightOutcome.ApiSetupRequired;
        }

        if (string.IsNullOrWhiteSpace(modelId) || ResolveInstalledModel(modelId) is null)
        {
            Failure = SessionFailureCode.ModelRequired;
            TransitionTo(SessionState.Idle);
            return SessionPreflightOutcome.ModelSelectionRequired;
        }

        TransitionTo(SessionState.SelectingSource);
        return SessionPreflightOutcome.SourceSelectionRequired;
    }

    public bool ChooseSource(CaptureSource source, bool microphoneEnabled, OpenWindowCandidate? windowTarget = null)
    {
        if (State is not (SessionState.SelectingSource or SessionState.ReselectingSource))
        {
            throw new InvalidOperationException($"A source cannot be selected while the session is {State}.");
        }

        _recoveryFlow = State == SessionState.ReselectingSource;
        SelectedSource = source;
        SelectedWindowTarget = source == CaptureSource.Window ? windowTarget : null;
        MicrophoneEnabled = microphoneEnabled;
        CurrentDisclosure = CreateDisclosureContext(source, microphoneEnabled, SelectedWindowTarget);
        Notice = null;
        TransitionTo(SessionState.Disclosure);
        return RequiresFullDisclosure;
    }

    /// <summary>Records the mock local acknowledgement only after explicit confirmation.</summary>
    public void ConfirmDisclosure()
    {
        EnsureState(SessionState.Disclosure);
        if (CurrentDisclosure is null)
        {
            throw new InvalidOperationException("A disclosure context is required before confirmation.");
        }

        lock (_acknowledgementSync)
        {
            _acknowledgedContexts.Add(CurrentDisclosure.AcknowledgementKey);
        }

        EngageWindowLockIfNeeded(DateTimeOffset.UtcNow);
        Failure = null;
        Notice = null;
        TransitionTo(SessionState.Connecting);
    }

    public void CancelDisclosure()
    {
        EnsureState(SessionState.Disclosure);
        _captureScopeGuard.ReleaseLock();
        CurrentDisclosure = null;
        if (_recoveryFlow)
        {
            Notice = "Still paused. No new source was confirmed and no content was sent.";
            Failure = SessionFailureCode.RecoveryCancelled;
            TransitionTo(SessionState.Interrupted);
        }
        else
        {
            SelectedWindowTarget = null;
            Notice = null;
            Failure = null;
            TransitionTo(SessionState.Idle);
        }
    }

    public void CompleteMockConnection(DateTimeOffset nowUtc)
    {
        EnsureState(SessionState.Connecting);
        EngageWindowLockIfNeeded(nowUtc);
        if (_hasBeenActive)
        {
            _activeTime.Resume(nowUtc);
        }
        else
        {
            _activeTime.Start(nowUtc);
        }

        _hasBeenActive = true;
        Failure = null;
        Notice = "Mock connection ready; no provider or capture service is connected.";
        TransitionTo(SessionState.Active);
    }

    public void FailConnection()
    {
        EnsureState(SessionState.Connecting);
        _captureScopeGuard.ReleaseLock();
        CurrentDisclosure = null;
        if (!_recoveryFlow)
        {
            SelectedWindowTarget = null;
        }

        Failure = SessionFailureCode.ConnectionFailed;
        Notice = null;
        TransitionTo(_recoveryFlow ? SessionState.Interrupted : SessionState.Idle);
    }

    public void CancelConnecting()
    {
        EnsureState(SessionState.Connecting);
        _captureScopeGuard.ReleaseLock();
        CurrentDisclosure = null;
        if (_recoveryFlow)
        {
            Failure = SessionFailureCode.RecoveryCancelled;
            Notice = "Retry cancelled. The logical session remains paused.";
            TransitionTo(SessionState.Interrupted);
        }
        else
        {
            SelectedWindowTarget = null;
            Failure = null;
            Notice = null;
            TransitionTo(SessionState.Idle);
        }
    }

    public void FailSource(SessionFailureCode failure)
    {
        if (State is not (SessionState.SelectingSource or SessionState.ReselectingSource))
        {
            throw new InvalidOperationException("Source failure must occur while choosing a source.");
        }
        if (failure is not (SessionFailureCode.SourceUnavailable or SessionFailureCode.PermissionDenied))
        {
            throw new ArgumentOutOfRangeException(nameof(failure), "Only source or permission failures are valid here.");
        }

        _captureScopeGuard.ReleaseLock();
        if (_recoveryFlow || State == SessionState.ReselectingSource)
        {
            Failure = failure;
            Notice = "The logical session is retained and active time remains paused.";
            TransitionTo(SessionState.Interrupted);
        }
        else
        {
            SelectedWindowTarget = null;
            Failure = failure;
            Notice = null;
            TransitionTo(SessionState.Idle);
        }
    }

    public void Interrupt(SessionFailureCode failure, DateTimeOffset nowUtc)
    {
        EnsureState(SessionState.Active);
        if (failure is not (SessionFailureCode.ProviderDisconnected or SessionFailureCode.CaptureSourceLost))
        {
            throw new ArgumentOutOfRangeException(nameof(failure), "An active session can be interrupted by disconnect or capture loss.");
        }

        if (failure == SessionFailureCode.CaptureSourceLost)
        {
            _captureScopeGuard.ReleaseLock();
            SelectedWindowTarget = null;
        }

        _activeTime.Pause(nowUtc);
        _recoveryFlow = true;
        Failure = failure;
        Notice = "The logical session remains open and the active-time clock is paused.";
        TransitionTo(SessionState.Interrupted);
    }

    /// <summary>
    /// Validates that the currently locked shared window still exists and matches the bound process identifier.
    /// When validation fails, releases the capture lock and transitions into capture-loss handling without fallback.
    /// </summary>
    public bool ValidateLockedWindowIntegrity(Func<nint, int, bool> windowIntegrityChecker, DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(windowIntegrityChecker);

        if (SelectedSource != CaptureSource.Window ||
            (State != SessionState.Connecting && State != SessionState.Active))
        {
            return true;
        }

        var activeLock = _captureScopeGuard.CurrentLock;
        var targetHandle = activeLock?.LockedWindowHandle ?? SelectedWindowTarget?.Handle ?? nint.Zero;
        var expectedProcessId = activeLock?.LockedProcessId ?? SelectedWindowTarget?.ProcessId ?? 0;

        if (targetHandle != nint.Zero && windowIntegrityChecker(targetHandle, expectedProcessId))
        {
            return true;
        }

        _captureScopeGuard.ReleaseLock();
        SelectedWindowTarget = null;

        if (State == SessionState.Active)
        {
            Interrupt(SessionFailureCode.CaptureSourceLost, nowUtc);
        }
        else
        {
            CurrentDisclosure = null;
            Failure = SessionFailureCode.CaptureSourceLost;
            Notice = _recoveryFlow
                ? "The logical session remains open and the active-time clock is paused."
                : "The selected window is no longer available.";
            TransitionTo(_recoveryFlow ? SessionState.Interrupted : SessionState.Idle);
        }

        return false;
    }

    public void RetryAndResume()
    {
        EnsureState(SessionState.Interrupted);
        _recoveryFlow = true;
        EngageWindowLockIfNeeded(DateTimeOffset.UtcNow);
        Notice = null;
        TransitionTo(SessionState.Connecting);
    }

    public void BeginSourceReselection()
    {
        EnsureState(SessionState.Interrupted);
        _captureScopeGuard.ReleaseLock();
        _recoveryFlow = true;
        Notice = null;
        TransitionTo(SessionState.ReselectingSource);
    }

    public void CancelSourceSelection()
    {
        EnsureState(State is SessionState.SelectingSource or SessionState.ReselectingSource ? State : throw new InvalidOperationException("Source selection is not active."));
        if (State == SessionState.ReselectingSource || _recoveryFlow)
        {
            Failure = SessionFailureCode.RecoveryCancelled;
            Notice = "Source selection was cancelled. The session remains paused.";
            TransitionTo(SessionState.Interrupted);
        }
        else
        {
            SelectedWindowTarget = null;
            Failure = null;
            Notice = null;
            TransitionTo(SessionState.Idle);
        }
    }

    public void BeginStopping(DateTimeOffset nowUtc)
    {
        if (State is not (SessionState.Active or SessionState.Interrupted))
        {
            throw new InvalidOperationException($"A session cannot be stopped from {State}.");
        }

        _activeTime.Pause(nowUtc);
        TransitionTo(SessionState.Stopping);
    }

    public void CompleteStopping()
    {
        EnsureState(SessionState.Stopping);
        _captureScopeGuard.ReleaseLock();
        _activeTime.Reset();
        _hasBeenActive = false;
        _recoveryFlow = false;
        CurrentDisclosure = null;
        SelectedWindowTarget = null;
        Failure = null;
        Notice = null;
        TransitionTo(SessionState.Idle);
    }

    private void EngageWindowLockIfNeeded(DateTimeOffset nowUtc)
    {
        if (SelectedSource == CaptureSource.Window && SelectedWindowTarget is { Handle: not 0 } target)
        {
            var current = _captureScopeGuard.CurrentLock;
            if (current is null ||
                current.LockedWindowHandle != target.Handle ||
                current.LockedProcessId != target.ProcessId)
            {
                _captureScopeGuard.LockToWindow(target.Handle, target.ProcessId, nowUtc);
            }
        }
        else
        {
            _captureScopeGuard.ReleaseLock();
        }
    }

    public void ClearIdleFailure()
    {
        EnsureState(SessionState.Idle);
        Failure = null;
        Notice = null;
    }

    public void ResetPreview(DateTimeOffset nowUtc)
    {
        switch (State)
        {
            case SessionState.Idle:
                ClearIdleFailure();
                break;
            case SessionState.Active:
            case SessionState.Interrupted:
                BeginStopping(nowUtc);
                CompleteStopping();
                break;
            case SessionState.Stopping:
                CompleteStopping();
                break;
            case SessionState.Connecting:
                CancelConnecting();
                if (State == SessionState.Interrupted)
                {
                    BeginStopping(nowUtc);
                    CompleteStopping();
                }
                break;
            case SessionState.Disclosure:
                CancelDisclosure();
                if (State == SessionState.Interrupted)
                {
                    BeginStopping(nowUtc);
                    CompleteStopping();
                }
                break;
            case SessionState.ReselectingSource:
                CancelSourceSelection();
                BeginStopping(nowUtc);
                CompleteStopping();
                break;
            case SessionState.SelectingSource:
                CancelSourceSelection();
                break;
            case SessionState.Preflight:
                TransitionTo(SessionState.Idle);
                ClearIdleFailure();
                break;
            default:
                throw new ArgumentOutOfRangeException();
        }

        _acknowledgedContexts.Clear();
        _captureScopeGuard.ReleaseLock();
        _activeTime.Reset();
        _hasBeenActive = false;
        _recoveryFlow = false;
        CurrentDisclosure = null;
        SelectedWindowTarget = null;
    }

    public void PreviewSourceFailure(string? modelId, CaptureSource source, bool microphoneEnabled, SessionFailureCode failure, DateTimeOffset nowUtc)
    {
        ResetPreview(nowUtc);
        _ = BeginPreflight(modelId, mockCredentialAvailable: true, source, microphoneEnabled, nowUtc);
        FailSource(failure);
    }

    public void PreviewConnectionFailure(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        ResetPreview(nowUtc);
        _ = BeginPreflight(modelId, mockCredentialAvailable: true, source, microphoneEnabled, nowUtc);
        _ = ChooseSource(source, microphoneEnabled);
        ConfirmDisclosure();
        FailConnection();
    }

    public void PreviewConnecting(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        ResetPreview(nowUtc);
        _ = BeginPreflight(modelId, mockCredentialAvailable: true, source, microphoneEnabled, nowUtc);
        _ = ChooseSource(source, microphoneEnabled);
        ConfirmDisclosure();
    }

    public void PreviewActive(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        PreviewConnecting(modelId, source, microphoneEnabled, nowUtc);
        CompleteMockConnection(nowUtc);
    }

    public void PreviewProviderDisconnect(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        PreviewActive(modelId, source, microphoneEnabled, nowUtc.AddSeconds(-30));
        Interrupt(SessionFailureCode.ProviderDisconnected, nowUtc);
    }

    public void PreviewCaptureLoss(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        PreviewActive(modelId, source, microphoneEnabled, nowUtc.AddSeconds(-30));
        Interrupt(SessionFailureCode.CaptureSourceLost, nowUtc);
    }

    public void PreviewCancelledRecovery(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        PreviewCaptureLoss(modelId, source, microphoneEnabled, nowUtc.AddSeconds(-30));
        BeginSourceReselection();
        CancelSourceSelection();
    }

    public void PreviewRecoverySourceFailure(string? modelId, CaptureSource source, bool microphoneEnabled, SessionFailureCode failure, DateTimeOffset nowUtc)
    {
        PreviewCaptureLoss(modelId, source, microphoneEnabled, nowUtc);
        BeginSourceReselection();
        FailSource(failure);
    }

    public void PreviewFailedResume(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        PreviewProviderDisconnect(modelId, source, microphoneEnabled, nowUtc);
        RetryAndResume();
        FailConnection();
    }

    private ModelCatalogEntry? ResolveInstalledModel(string? modelId) =>
        string.IsNullOrWhiteSpace(modelId)
            ? null
            : _catalogSource?.FindInstalledModel(modelId) ?? MockModelCatalog.FindModel(modelId);

    private ProviderDisclosureContext CreateDisclosureContext(
        CaptureSource source,
        bool microphoneEnabled,
        OpenWindowCandidate? windowTarget = null)
    {
        var model = ResolveInstalledModel(SelectedModelId)
            ?? throw new InvalidOperationException("The selected model is not in the mock catalog.");
        var providers = _catalogSource?.Providers ?? MockModelCatalog.Providers;
        var provider = providers.First(item => item.Models.Any(candidate => candidate.Id == model.Id));
        var revision = _revisionSource?.GetProviderCredentialRevision(provider.Id) ?? 0;
        return new ProviderDisclosureContext(
            provider.Id,
            provider.DisplayName,
            model.Id,
            model.DisplayName,
            source,
            microphoneEnabled,
            "Unverified",
            provider.TermsUrl ?? "https://example.com/",
            revision,
            MockPolicyContextVersion,
            windowTarget);
    }

    private void TransitionTo(SessionState target)
    {
        SessionTransitionRules.EnsureTransition(State, target);
        State = target;
    }

    private void EnsureState(SessionState expected)
    {
        if (State != expected)
        {
            throw new InvalidOperationException($"Expected session state {expected}, current state is {State}.");
        }
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Session timestamps must use UTC offset zero.", parameterName);
        }
    }
}
