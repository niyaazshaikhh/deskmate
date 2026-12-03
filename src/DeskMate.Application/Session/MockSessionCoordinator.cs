using DeskMate.Application.Capture;
using System.Diagnostics;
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
    OpenWindowCandidate? WindowTarget = null,
    bool IsLocalTesting = false,
    string? ProviderDataUse = null,
    bool IsLiveExternalProvider = false)
{
    public string QualifiedModelId => ProviderModelIdentity.Create(ProviderId, ModelId);

    public string SourceLabel => Source switch
    {
        CaptureSource.Window => WindowTarget is not null && !string.IsNullOrWhiteSpace(WindowTarget.Title)
            ? $"Window · {WindowTarget.Title}"
            : "Window",
        CaptureSource.FullScreen => "Windows Main monitor",
        _ => "Unknown source"
    };

}

/// <summary>
/// Owns session transitions and operational history. Provider and capture work run through application ports.
/// </summary>
public sealed class MockSessionCoordinator
{
    private readonly ActiveTimeTracker _activeTime = new();
    private readonly HashSet<string> _inMemoryDisclosureModelIds = new(StringComparer.OrdinalIgnoreCase);
    private readonly ICaptureScopeGuard _captureScopeGuard;
    private MockUiStateStore? _stateStore;
    private bool _recoveryFlow;
    private bool _hasBeenActive;
    private bool _isDebugPreview;
    private SessionHistoryDraft? _historyDraft;
    private int _connectionAttempt;

    private sealed class SessionHistoryDraft(DateTimeOffset startedAtUtc, string timeZoneId, string modelId, HistoryCaptureKind captureKind)
    {
        private readonly List<HistoryLifecycleEvent> _events = [];

        public void Add(HistoryLifecycleKind kind, DateTimeOffset nowUtc)
        {
            // Preserve timeline order if the system clock moves backwards during a session.
            var previous = _events.Count == 0 ? startedAtUtc : _events[^1].OccurredAtUtc;
            _events.Add(new HistoryLifecycleEvent(nowUtc < previous ? previous : nowUtc, kind));
        }

        public HistoryRecord Finish(TimeSpan activeDuration) => new(
            Guid.NewGuid().ToString("N"), startedAtUtc, _events[^1].OccurredAtUtc, timeZoneId,
            activeDuration, modelId, captureKind, _events.ToArray());
    }

    public MockSessionCoordinator(MockUiStateStore? stateStore = null, ICaptureScopeGuard? captureScopeGuard = null)
    {
        _stateStore = stateStore;
        _captureScopeGuard = captureScopeGuard ?? new CaptureScopeGuard();
    }

    /// <summary>Gets the single-window capture scope guard bound to this session coordinator.</summary>
    public ICaptureScopeGuard CaptureScopeGuard => _captureScopeGuard;

    public void BindStateStore(MockUiStateStore stateStore) =>
        _stateStore = stateStore ?? throw new ArgumentNullException(nameof(stateStore));

    public SessionState State { get; private set; } = SessionState.Idle;
    public int ConnectionAttempt => Volatile.Read(ref _connectionAttempt);
    public bool IsDebugPreview => _isDebugPreview;
    public SessionFailureCode? Failure { get; private set; }
    public string? Notice { get; private set; }
    public string? SelectedModelId { get; private set; }
    public CaptureSource SelectedSource { get; private set; } = CaptureSource.Window;
    public OpenWindowCandidate? SelectedWindowTarget { get; private set; }
    public bool MicrophoneEnabled { get; private set; }
    public ProviderDisclosureContext? CurrentDisclosure { get; private set; }

    public bool HasActiveSession => _hasBeenActive && State is (
        SessionState.Active or SessionState.Interrupted or SessionState.ReselectingSource or
        SessionState.Disclosure or SessionState.Connecting or SessionState.Stopping);

    public string? ActiveProviderId
    {
        get
        {
            if (State is SessionState.Idle or SessionState.Preflight)
            {
                return null;
            }

            if (CurrentDisclosure?.ProviderId is { Length: > 0 } disclosureProvider)
            {
                return disclosureProvider;
            }

            if (ResolveInstalledModel(SelectedModelId)?.ProviderId is { Length: > 0 } resolvedProvider)
            {
                return resolvedProvider;
            }

            if (SelectedModelId is { } selected && selected.IndexOf('/') is var slashIndex && slashIndex > 0)
            {
                return selected[..slashIndex];
            }

            return null;
        }
    }

    public bool IsProviderInActiveSession(string? providerId) =>
        !string.IsNullOrWhiteSpace(providerId) &&
        ActiveProviderId is { } activeId &&
        StringComparer.OrdinalIgnoreCase.Equals(activeId, providerId.Trim());

    public bool ActiveTimeIsRunning => _activeTime.IsRunning;
    public TimeSpan ActiveElapsed(DateTimeOffset nowUtc) => _activeTime.ElapsedAt(nowUtc);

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
        SelectedModelId = ResolveInstalledModel(modelId)?.QualifiedId;
        SelectedSource = source;
        MicrophoneEnabled = microphoneEnabled;
        _recoveryFlow = false;
        _isDebugPreview = false;
        TransitionTo(SessionState.Preflight);

        // A missing credential must keep a new attempt in Home/Idle and route to API setup.
        if (!mockCredentialAvailable)
        {
            Failure = SessionFailureCode.CredentialRequired;
            TransitionTo(SessionState.Idle);
            return SessionPreflightOutcome.ApiSetupRequired;
        }

        if (SelectedModelId is null)
        {
            Failure = SessionFailureCode.ModelRequired;
            TransitionTo(SessionState.Idle);
            return SessionPreflightOutcome.ModelSelectionRequired;
        }

        if (source == CaptureSource.Window)
        {
            TransitionTo(SessionState.SelectingSource);
        }

        return SessionPreflightOutcome.SourceSelectionRequired;
    }

    /// <summary>Returns whether this model requires first-use disclosure.</summary>
    public bool ChooseSource(
        CaptureSource source,
        bool microphoneEnabled,
        OpenWindowCandidate? windowTarget = null,
        Action<OpenWindowCandidate>? beforeWindowLock = null)
    {
        var context = SetSourceContext(source, microphoneEnabled, windowTarget);
        if (_stateStore?.HasAcknowledgedModelDisclosure(context.QualifiedModelId)
            ?? _inMemoryDisclosureModelIds.Contains(context.QualifiedModelId))
        {
            StartConnecting(beforeWindowLock);
            return false;
        }

        TransitionTo(SessionState.Disclosure);
        return true;
    }

    /// <summary>Records the local acknowledgement only after explicit confirmation.</summary>
    public void ConfirmDisclosure(Action<OpenWindowCandidate>? beforeWindowLock = null)
    {
        EnsureState(SessionState.Disclosure);
        var context = CurrentDisclosure
            ?? throw new InvalidOperationException("A disclosure context is required before confirmation.");
        if (_stateStore is not null)
        {
            _stateStore.MarkModelDisclosureAcknowledged(context.QualifiedModelId);
        }
        else
        {
            _inMemoryDisclosureModelIds.Add(context.QualifiedModelId);
        }

        StartConnecting(beforeWindowLock);
    }

    private ProviderDisclosureContext SetSourceContext(CaptureSource source, bool microphoneEnabled, OpenWindowCandidate? windowTarget)
    {
        if (State is not (SessionState.Preflight or SessionState.SelectingSource or SessionState.ReselectingSource))
        {
            throw new InvalidOperationException($"A source cannot be selected while the session is {State}.");
        }

        var selectedWindow = source == CaptureSource.Window ? windowTarget : null;
        if (selectedWindow is { Handle: 0 } or { ProcessId: <= 0 })
        {
            throw new ArgumentException("A selected window requires a handle and owning process.", nameof(windowTarget));
        }

        var context = CreateDisclosureContext(source, microphoneEnabled, selectedWindow);
        _recoveryFlow = State == SessionState.ReselectingSource;
        SelectedSource = source;
        SelectedWindowTarget = selectedWindow;
        MicrophoneEnabled = microphoneEnabled;
        CurrentDisclosure = context;
        Notice = null;
        return context;
    }

    private void StartConnecting(Action<OpenWindowCandidate>? beforeWindowLock)
    {
        if (SelectedWindowTarget is { } windowTarget)
        {
            beforeWindowLock?.Invoke(windowTarget);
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

    public void CompleteMockConnection(DateTimeOffset nowUtc) =>
        CompleteConnection(nowUtc, "Mock connection ready; no provider or capture service is connected.");

    private void CompleteConnection(DateTimeOffset nowUtc, string? notice)
    {
        EnsureState(SessionState.Connecting);
        if (_hasBeenActive)
        {
            _activeTime.Resume(nowUtc);
            _historyDraft?.Add(HistoryLifecycleKind.SessionResumed, nowUtc);
        }
        else
        {
            _activeTime.Start(nowUtc);
            if (!_isDebugPreview && _stateStore is not null && SelectedModelId is { } modelId)
            {
                var captureKind = SelectedSource == CaptureSource.Window ? HistoryCaptureKind.Window : HistoryCaptureKind.FullScreen;
                _historyDraft = new SessionHistoryDraft(nowUtc, TimeZoneInfo.Local.Id, modelId, captureKind);
                _historyDraft.Add(HistoryLifecycleKind.SessionActivated, nowUtc);
            }
        }

        _historyDraft?.Add(HistoryLifecycleKind.ConnectionSucceeded, nowUtc);
        _historyDraft?.Add(HistoryLifecycleKind.CaptureStarted, nowUtc);
        _hasBeenActive = true;
        Failure = null;
        Notice = notice;
        TransitionTo(SessionState.Active);
    }

    public Task<bool> TryActivateCaptureAsync(IScreenCaptureService capture, CancellationToken cancellationToken = default) =>
        TryActivateCaptureAsync(capture, null, null, cancellationToken);

    public async Task<bool> TryActivateCaptureAsync(IScreenCaptureService capture, LiveModelSession? liveSession,
        ModelSessionStartRequest? request, CancellationToken cancellationToken = default)
    {
        EnsureState(SessionState.Connecting);
        var attempt = ConnectionAttempt;
        var window = SelectedWindowTarget;
        var options = new CaptureStartOptions(SelectedSource, window?.Handle ?? 0, window?.ProcessId ?? 0, TimeSpan.FromSeconds(1));
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var providerStart = liveSession is null ? Task.FromResult<SessionFailureCode?>(null) : StartProviderAsync();
        var captureStart = StartCaptureAsync();
        await Task.WhenAll(providerStart, captureStart);
        var failure = await providerStart ?? await captureStart;

        if (failure is null && !startup.IsCancellationRequested && capture.IsCapturing &&
            State == SessionState.Connecting && ConnectionAttempt == attempt)
        {
            CompleteConnection(DateTimeOffset.UtcNow, null);
            return true;
        }

        await Task.WhenAll(RollBackAsync(() => capture.StopAsync()),
            liveSession is null ? Task.CompletedTask : RollBackAsync(liveSession.StopAsync));
        if (State == SessionState.Connecting && ConnectionAttempt == attempt)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                CancelConnecting();
            }
            else if (failure == SessionFailureCode.ConnectionFailed)
            {
                FailConnection();
            }
            else
            {
                FailCaptureStart(failure ?? SessionFailureCode.CaptureSourceLost);
            }
        }

        return false;

        async Task<SessionFailureCode?> StartProviderAsync()
        {
            if (request is null || string.IsNullOrWhiteSpace(request.CredentialSecret))
            {
                await startup.CancelAsync();
                return SessionFailureCode.CredentialRequired;
            }

            try
            {
                await liveSession!.ConnectAsync(request, startup.Token);
                return null;
            }
            catch (OperationCanceledException) when (startup.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                await startup.CancelAsync();
                return SessionFailureCode.ConnectionFailed;
            }
        }

        async Task<SessionFailureCode?> StartCaptureAsync()
        {
            try
            {
                startup.Token.ThrowIfCancellationRequested();
                await capture.StartAsync(options, startup.Token);
                if (capture.IsCapturing)
                {
                    return null;
                }

                await startup.CancelAsync();
                return SessionFailureCode.CaptureSourceLost;
            }
            catch (OperationCanceledException) when (startup.IsCancellationRequested)
            {
                return null;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
#if DEBUG
                var code = error is ScreenCaptureException diagnosed ? diagnosed.NativeError : error.HResult;
                Debug.WriteLine($"DeskMate capture start failed: {options.Source}, code 0x{code:X8}.");
#endif
                await startup.CancelAsync();
                return error switch
                {
                    ScreenCaptureException captureError => captureError.Failure,
                    UnauthorizedAccessException => SessionFailureCode.PermissionDenied,
                    CaptureScopeViolationException => SessionFailureCode.CaptureSourceLost,
                    _ => SessionFailureCode.SourceUnavailable
                };
            }
        }
    }

    private static async Task RollBackAsync(Func<Task> stop)
    {
        try
        {
            await stop().ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Release the scope and surface the startup failure even when a side is already closed.
        }
    }

    private void FailCaptureStart(SessionFailureCode failure)
    {
        _captureScopeGuard.ReleaseLock();
        CurrentDisclosure = null;
        if (!_recoveryFlow || failure == SessionFailureCode.CaptureSourceLost)
        {
            SelectedWindowTarget = null;
        }

        Failure = failure;
        Notice = null;
        TransitionTo(_recoveryFlow ? SessionState.Interrupted : SessionState.Idle);
    }

    public bool ReportCaptureLoss(int connectionAttempt, DateTimeOffset nowUtc)
    {
        if (connectionAttempt != ConnectionAttempt || State is not (SessionState.Connecting or SessionState.Active))
        {
            return false;
        }

        FailLockedWindow(nowUtc);
        return true;
    }

    public void FailConnection(DateTimeOffset? nowUtc = null)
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
        _historyDraft?.Add(HistoryLifecycleKind.ConnectionFailed, nowUtc ?? DateTimeOffset.UtcNow);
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
        if (State is not (SessionState.Preflight or SessionState.SelectingSource or SessionState.ReselectingSource or SessionState.Disclosure))
        {
            throw new InvalidOperationException("Source failure must occur while choosing a source.");
        }
        if (failure is not (SessionFailureCode.SourceUnavailable or SessionFailureCode.PermissionDenied or SessionFailureCode.CaptureSourceLost))
        {
            throw new ArgumentOutOfRangeException(nameof(failure), "Only source or permission failures are valid here.");
        }

        _captureScopeGuard.ReleaseLock();
        CurrentDisclosure = null;
        if (failure == SessionFailureCode.CaptureSourceLost)
        {
            SelectedWindowTarget = null;
        }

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
            CurrentDisclosure = null;
        }

        _activeTime.Pause(nowUtc);
        _historyDraft?.Add(HistoryLifecycleKind.SessionInterrupted, nowUtc);
        _historyDraft?.Add(HistoryLifecycleKind.CaptureStopped, nowUtc);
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

        if (SelectedWindowTarget is not { } target ||
            (_captureScopeGuard.CurrentLock is { } activeLock &&
             activeLock.LockedWindowHandle == target.Handle &&
             activeLock.LockedProcessId == target.ProcessId &&
             windowIntegrityChecker(activeLock.LockedWindowHandle, activeLock.LockedProcessId)))
        {
            return true;
        }

        FailLockedWindow(nowUtc);
        return false;
    }

    /// <summary>Applies a watchdog result to the same lock on the session's owning thread.</summary>
    public bool ReportLockedWindowLoss(CaptureScopeLock expectedLock, DateTimeOffset nowUtc)
    {
        if (!ReferenceEquals(_captureScopeGuard.CurrentLock, expectedLock) ||
            State is not (SessionState.Active or SessionState.Connecting or SessionState.Interrupted))
        {
            return false;
        }

        FailLockedWindow(nowUtc);
        return true;
    }

    private void FailLockedWindow(DateTimeOffset nowUtc)
    {
        if (State == SessionState.Active)
        {
            Interrupt(SessionFailureCode.CaptureSourceLost, nowUtc);
            return;
        }

        _captureScopeGuard.ReleaseLock();
        SelectedWindowTarget = null;
        CurrentDisclosure = null;
        Failure = SessionFailureCode.CaptureSourceLost;
        Notice = _recoveryFlow
            ? "The logical session remains open and the active-time clock is paused."
            : "The selected capture source is no longer available.";
        if (State == SessionState.Connecting)
        {
            TransitionTo(_recoveryFlow ? SessionState.Interrupted : SessionState.Idle);
        }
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
        if (State == SessionState.Active)
        {
            _historyDraft?.Add(HistoryLifecycleKind.CaptureStopped, nowUtc);
        }

        _historyDraft?.Add(HistoryLifecycleKind.SessionEnded, nowUtc);
        TransitionTo(SessionState.Stopping);
    }

    public void CompleteStopping()
    {
        EnsureState(SessionState.Stopping);
        _captureScopeGuard.ReleaseLock();
        var record = _historyDraft?.Finish(_activeTime.ElapsedAt(DateTimeOffset.UtcNow));
        _historyDraft = null;
        _activeTime.Reset();
        _hasBeenActive = false;
        _recoveryFlow = false;
        CurrentDisclosure = null;
        SelectedWindowTarget = null;
        Failure = null;
        Notice = null;
        TransitionTo(SessionState.Idle);
        if (record is not null)
        {
            _stateStore?.RecordCompletedSession(record, record.EndedAtUtc);
        }
    }

    private void EngageWindowLockIfNeeded(DateTimeOffset nowUtc)
    {
        if (SelectedSource == CaptureSource.Window && SelectedWindowTarget is { } target)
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
        PreviewConnecting(modelId, source, microphoneEnabled, nowUtc);
        FailConnection();
    }

    public void PreviewConnecting(string? modelId, CaptureSource source, bool microphoneEnabled, DateTimeOffset nowUtc)
    {
        ResetPreview(nowUtc);
        _ = BeginPreflight(modelId, mockCredentialAvailable: true, source, microphoneEnabled, nowUtc);
        _isDebugPreview = true;
        SetSourceContext(source, microphoneEnabled, windowTarget: null);
        StartConnecting(beforeWindowLock: null);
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
            : _stateStore is { } store ? store.FindInstalledModel(modelId) : MockModelCatalog.FindModel(modelId);

    private ProviderDisclosureContext CreateDisclosureContext(
        CaptureSource source,
        bool microphoneEnabled,
        OpenWindowCandidate? windowTarget = null)
    {
        var model = ResolveInstalledModel(SelectedModelId)
            ?? throw new InvalidOperationException("The selected model is not in the mock catalog.");
        var providers = _stateStore?.Providers ?? MockModelCatalog.Providers;
        var provider = providers.First(item => StringComparer.OrdinalIgnoreCase.Equals(item.Id, model.ProviderId));
        return new ProviderDisclosureContext(
            provider.Id,
            provider.DisplayName,
            model.Id,
            model.DisplayName,
            source,
            microphoneEnabled,
            "Unverified",
            provider.TermsUrl ?? "https://example.com/",
            windowTarget,
            provider.Origin == ProviderOrigin.LocalTesting && !_isDebugPreview,
            provider.Summary,
            provider.Origin is ProviderOrigin.External or ProviderOrigin.Registry && !_isDebugPreview);
    }

    private void TransitionTo(SessionState target)
    {
        SessionTransitionRules.EnsureTransition(State, target);
        if (target == SessionState.Connecting)
        {
            Interlocked.Increment(ref _connectionAttempt);
        }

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
