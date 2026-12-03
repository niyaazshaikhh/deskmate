using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeskMate.App;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Application.Audio;
using DeskMate.Application.Capture;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Path = Avalonia.Controls.Shapes.Path;

namespace DeskMate.App.Views;

public partial class HomeView : UserControl
{
    private const string ShieldAlertPathData = "M12 22s8-4 8-11V5l-8-3-8 3v6c0 7 8 11 8 11ZM12 8v4M12 16h.01";
    private static readonly TimeSpan PickerDrainTimeout = TimeSpan.FromMilliseconds(350);
    private Action<string> _navigate = static _ => { };
    private MockSessionCoordinator _session = new();
    private MockUiStateStore _sharedState = new();
    private IWindowPickerService _windowPickerService = new MockWindowPickerService();
    private IScreenCaptureService? _screenCapture;
    private IModelProtocolAdapterRegistry? _protocolAdapters;
    private IAudioPlaybackService? _audioPlayback;
    private IAudioCaptureService? _audioCapture;
    private LiveModelSession? _liveModel;
    private Task _providerShutdown = Task.CompletedTask;
    private string? _providerFailure;
    private CancellationTokenSource? _captureStartup;
    private Task _startupFinished = Task.CompletedTask;
    private Task _captureShutdown = Task.CompletedTask;
    private bool _usesLiveCapture;
    private readonly DispatcherTimer _connectionTimer = new() { Interval = TimeSpan.FromMilliseconds(900) };
    private readonly DispatcherTimer _activeTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DispatcherTimer _stopTimer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private MainWindow? _ownerWindow;
    private SessionOverlayWindow? _sessionOverlay;
    private Button? _firstRecoveryAction;
    private CaptureSource _selectedSource = CaptureSource.Window;
    private SessionFailureCode? _lastRenderedRecoveryFailure;
    private SessionState _lastRenderedRecoveryState = SessionState.Idle;
    private bool _settingsSubscribed;
    private bool _isShellForegroundActive = true;
    private bool _timersHooked;
    private bool _shellClosed;
#if DEBUG
    private string? _stateSwitcherMessage;
#endif

    private void SetDebugStateSwitcherMessage(string? message)
    {
#if DEBUG
        _stateSwitcherMessage = message;
#endif
    }

    public SessionState CurrentSessionState => _session.State;

    public bool CanStopCurrentSession => ShellSessionPolicy.CanStopSession(_session.State);

    public event EventHandler? SessionStateChanged;

    /// <summary>Indicates whether the assembly was built in Debug configuration.</summary>
    public static bool IsDebugBuild =>
#if DEBUG
        true;
#else
        false;
#endif

    /// <summary>Returns <see langword="true"/> only when mock preview controls/badges should be visible.</summary>
    public static bool ShouldShowMockChrome(bool isDebugBuild) => isDebugBuild;

    /// <summary>Resolves the active model ID across Debug state-switcher previews and Release settings.</summary>
    public static string? ResolveEffectiveModelId(
        string? sharedModelId,
        bool isDebugBuild,
        int mockSelectorIndex,
        string? selectedMockModelId) =>
        isDebugBuild
            ? (mockSelectorIndex < 0 ? null : sharedModelId ?? selectedMockModelId)
            : sharedModelId;

    /// <summary>Formats the hover tooltip for <see cref="StartSessionButton"/> across Debug and Release builds.</summary>
    public static string BuildStartSessionToolTip(SessionState state, string? shortcutGesture, bool isDebugBuild)
    {
        var gesture = string.IsNullOrWhiteSpace(shortcutGesture) ? "Ctrl + Alt + G" : shortcutGesture;
        if (isDebugBuild)
        {
            return state switch
            {
                SessionState.Active => $"Stop active session (mock preview; {gesture})",
                SessionState.Connecting => $"Cancel mock connection ({gesture})",
                SessionState.Stopping => "Stopping mock session…",
                _ => "Session start is a visual mock; no provider or capture is connected."
            };
        }

        return state switch
        {
            SessionState.Active => $"Stop Session ({gesture})",
            SessionState.Connecting => $"Cancel connection ({gesture})",
            SessionState.Stopping => "Stopping session…",
            _ => $"Start Session ({gesture})"
        };
    }

    /// <summary>Formats the accessibility name for <see cref="StartSessionButton"/> across Debug and Release builds.</summary>
    public static string BuildStartSessionAccessibleName(
        SessionState state,
        TimeSpan activeElapsed,
        string? shortcutGesture,
        bool isDebugBuild)
    {
        var gesture = string.IsNullOrWhiteSpace(shortcutGesture) ? "Ctrl + Alt + G" : shortcutGesture;
        if (isDebugBuild)
        {
            return state switch
            {
                SessionState.Active => $"Stop Session, active for {FormatElapsed(activeElapsed)}",
                SessionState.Connecting => "Connecting to a mock session",
                SessionState.Stopping => "Stopping mock session",
                _ => "Start Session (mock only; not connected)"
            };
        }

        return state switch
        {
            SessionState.Active => $"Stop Session, active for {FormatElapsed(activeElapsed)}",
            SessionState.Connecting => "Connecting session",
            SessionState.Stopping => "Stopping session",
            _ => $"Start Session ({gesture})"
        };
    }

    public HomeView()
    {
        InitializeComponent();
        ApplyBuildModePresentation(IsDebugBuild);
#if DEBUG
        InitializeMockStateSwitcher();
#endif
        AttachTimerHandlers();
        AttachedToVisualTree += OnHomeAttachedToVisualTree;
        DetachedFromVisualTree += OnHomeDetachedFromVisualTree;
        RenderSessionState();
    }

    public HomeView(Action<string> navigate) : this()
    {
        _navigate = navigate;
    }

    public void SetNavigationHandler(Action<string> navigate) => _navigate = navigate;

    public void Initialize(
        MockUiStateStore sharedState,
        MainWindow? ownerWindow = null,
        MockSessionCoordinator? sessionCoordinator = null,
        IWindowPickerService? windowPickerService = null,
        IScreenCaptureService? screenCapture = null,
        bool usesLiveCapture = false,
        IModelProtocolAdapterRegistry? protocolAdapters = null,
        IAudioPlaybackService? audioPlayback = null,
        IAudioCaptureService? audioCapture = null)
    {
        UnsubscribeSharedSettings();
        _ownerWindow = ownerWindow;
        _sharedState = sharedState ?? throw new ArgumentNullException(nameof(sharedState));
        _screenCapture = screenCapture;
        _usesLiveCapture = usesLiveCapture;
        _protocolAdapters = protocolAdapters;
        _audioPlayback = audioPlayback;
        _audioCapture = audioCapture;
        ApplyBuildModePresentation(IsDebugBuild);
        if (sessionCoordinator is not null)
        {
            _session = sessionCoordinator;
        }

        if (windowPickerService is not null)
        {
            _windowPickerService = windowPickerService;
        }

        SubscribeSharedSettings();
        _session.BindStateStore(_sharedState);
        ApplySharedSettings(_sharedState.Settings);
        UpdateRecentActivity();
#if DEBUG
        RefreshMockModelSelector();
#endif
    }

    private void OnHomeAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        AttachTimerHandlers();
        SubscribeSharedSettings();
        ApplySharedSettings(_sharedState.Settings);
        UpdateRecentActivity();
        SyncActiveTimerState();
    }

    private void OnHomeDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        UnsubscribeSharedSettings();
        _activeTimer.Stop();
    }

    private void SubscribeSharedSettings()
    {
        if (_settingsSubscribed || _sharedState is null)
        {
            return;
        }

        _sharedState.SettingsChanged += OnSharedSettingsChanged;
        _sharedState.CatalogChanged += OnSharedCatalogChanged;
        _sharedState.HistoryChanged += OnHistoryChanged;
        _settingsSubscribed = true;
    }

    private void UnsubscribeSharedSettings()
    {
        if (!_settingsSubscribed)
        {
            return;
        }

        _sharedState.SettingsChanged -= OnSharedSettingsChanged;
        _sharedState.CatalogChanged -= OnSharedCatalogChanged;
        _sharedState.HistoryChanged -= OnHistoryChanged;
        _settingsSubscribed = false;
    }

    private void OnSharedCatalogChanged(object? sender, EventArgs e)
    {
#if DEBUG
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshMockModelSelector();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshMockModelSelector);
        }
#endif
    }

    private void AttachTimerHandlers()
    {
        if (_timersHooked)
        {
            return;
        }

        _connectionTimer.Tick += OnMockConnectionElapsed;
        _activeTimer.Tick += OnActiveTimerTick;
        _stopTimer.Tick += OnStopAnimationElapsed;
        _timersHooked = true;
    }

    private void DetachTimerHandlers()
    {
        if (!_timersHooked)
        {
            return;
        }

        _connectionTimer.Tick -= OnMockConnectionElapsed;
        _activeTimer.Tick -= OnActiveTimerTick;
        _stopTimer.Tick -= OnStopAnimationElapsed;
        _timersHooked = false;
    }

    /// <summary>
    /// Pauses non-essential 1s elapsed-clock UI ticks while the shell is minimized or hidden to tray,
    /// resuming immediately on restore without losing elapsed accuracy (<see cref="ActiveTimeTracker"/> uses UTC timestamps).
    /// </summary>
    public void SetShellForegroundActive(bool active)
    {
        if (_isShellForegroundActive == active)
        {
            return;
        }

        _isShellForegroundActive = active;
        SyncActiveTimerState();
    }

    private void SyncActiveTimerState()
    {
        if (_session.State == SessionState.Active && _isShellForegroundActive && IsVisible)
        {
            ActiveTimerText.Text = FormatElapsed(_session.ActiveElapsed(DateTimeOffset.UtcNow));
            if (!_activeTimer.IsEnabled)
            {
                _activeTimer.Start();
            }
        }
        else
        {
            _activeTimer.Stop();
        }
    }

    public void ForceEndSessionOnExit()
    {
        DisposeSessionOnWindowClose();
        _providerShutdown.GetAwaiter().GetResult();
        if (_session.State != SessionState.Idle)
        {
            _session.ResetPreview(DateTimeOffset.UtcNow);
        }

        RenderSessionState();
    }

    public void DisposeSessionOnWindowClose()
    {
        _connectionTimer.Stop();
        _activeTimer.Stop();
        _stopTimer.Stop();
        StopCapture();
        if (_sessionOverlay is { } closingOverlay)
        {
            closingOverlay.Closed -= OnTrackedSessionOverlayClosed;
            _sessionOverlay = null;
            closingOverlay.Close();
        }
    }

    /// <summary>Releases shared-store subscriptions and timer event hooks when the owning shell window closes.</summary>
    public void DisposeOnShellClosed()
    {
        _shellClosed = true;
        DisposeSessionOnWindowClose();
        UnsubscribeSharedSettings();
        DetachTimerHandlers();
        AttachedToVisualTree -= OnHomeAttachedToVisualTree;
        DetachedFromVisualTree -= OnHomeDetachedFromVisualTree;
        RecoveryCardHost.Content = null;
        _firstRecoveryAction = null;
        _ownerWindow = null;
    }

    private void OnSharedSettingsChanged(AppSettings settings)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySharedSettings(settings);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplySharedSettings(settings));
        }
    }

    private void OnHistoryChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateRecentActivity();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateRecentActivity);
        }
    }

    private void UpdateRecentActivity()
    {
        var count = _sharedState.HistoryRecords.Count;
        HomeRecentHint.Text = count switch
        {
            0 => "No sessions yet",
            1 => "1 saved session",
            _ => $"{count} saved sessions"
        };
    }

    private void ApplyBuildModePresentation(bool isDebugBuild)
    {
        var showMockChrome = ShouldShowMockChrome(isDebugBuild);
        StateSwitcherHost.IsVisible = showMockChrome;
        StateSwitcherToggle.IsEnabled = showMockChrome;
        StateSwitcherPanel.IsVisible = false;
        SessionGuidanceMockBadge.IsVisible = showMockChrome;

        StartSessionFeedback.Text = _usesLiveCapture
            ? "Screen capture stays on this device. No provider is connected."
            : showMockChrome
            ? "Session start is not connected in this mock."
            : string.Empty;
        SourceSelectionSubtitle.Text = "Choose the window or primary display source before resuming.";
        Avalonia.Automation.AutomationProperties.SetName(
            OverlayUnavailableNotice,
            showMockChrome
                ? "Overlay unavailable in this app. Your mock session remains active; check DeskMate or the system tray for status."
                : "Overlay unavailable in this app. Your session is still active; check DeskMate or the system tray for status.");
        SessionGuidanceExchangeLabel.Text = showMockChrome
            ? "Latest exchange · fictional sample"
            : "Latest exchange";
        SessionGuidanceSampleBody.Text = showMockChrome
            ? "This sample response demonstrates a guidance-only explanation. DeskMate will not change files or operate another app."
            : "Guided explanations appear here during an active session. DeskMate will not change files or operate another app.";
    }

    private void ApplySharedSettings(AppSettings settings)
    {
        HomeShortcutText.Text = settings.Shortcut.ToString();
        Avalonia.Automation.AutomationProperties.SetName(
            KeyboardShortcutCard,
            $"Keyboard shortcut: open Settings to edit the Ctrl plus Alt plus {settings.Shortcut.Key} shortcut");
        UpdateStartSessionAnnotations();
    }

    private void OnQuickStartClick(object? sender, RoutedEventArgs e) => _navigate("Model");

    private void OnRecentActivityClick(object? sender, RoutedEventArgs e) => _navigate("History");

    private void OnShortcutCardClick(object? sender, RoutedEventArgs e)
    {
        if (TopLevel.GetTopLevel(this) is MainWindow mainWindow)
        {
            mainWindow.NavigateToSettingsShortcut();
        }
        else
        {
            _navigate("Settings");
        }
    }

#if DEBUG
    private void InitializeMockStateSwitcher()
    {
        RefreshMockModelSelector();
        MockSourceSelector.Items.Add(new ComboBoxItem { Content = "Capture a Window", Tag = CaptureSource.Window });
        MockSourceSelector.Items.Add(new ComboBoxItem { Content = "Capture full Screen", Tag = CaptureSource.FullScreen });
        MockSourceSelector.SelectedIndex = 0;
    }

    private void RefreshMockModelSelector()
    {
        var previousSelectedId = SelectedMockModelId;
        MockModelSelector.Items.Clear();
        foreach (var provider in _sharedState.Providers)
        {
            foreach (var model in provider.Models)
            {
                MockModelSelector.Items.Add(new ComboBoxItem
                {
                    Content = $"{model.DisplayName} · {provider.DisplayName}",
                    Tag = ProviderModelIdentity.Create(provider.Id, model.Id)
                });
            }
        }

        var match = previousSelectedId is null
            ? null
            : MockModelSelector.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Tag as string, previousSelectedId));
        if (match is not null)
        {
            MockModelSelector.SelectedItem = match;
        }
        else
        {
            MockModelSelector.SelectedIndex = MockModelSelector.Items.Count > 0 ? 0 : -1;
        }
    }
#endif

    private string? SelectedMockModelId => (MockModelSelector.SelectedItem as ComboBoxItem)?.Tag as string;
    private string? EffectiveSelectedModelId => ResolveEffectiveModelId(
        _sharedState.Settings.SelectedModelId,
        IsDebugBuild,
        MockModelSelector.SelectedIndex,
        SelectedMockModelId);
    private string? ResolveProviderId(string? modelId) => _sharedState.FindInstalledModel(modelId)?.ProviderId;
    private string? SelectedMockProviderId => ResolveProviderId(SelectedMockModelId);
    private CaptureSource MockSource => (MockSourceSelector.SelectedItem as ComboBoxItem)?.Tag is CaptureSource source ? source : CaptureSource.Window;
    private bool MockCredentialAvailable => IsCredentialAvailable(SelectedMockProviderId);
    private bool MockMicrophoneEnabled => IsDebugBuild && MockMicrophoneToggle.IsChecked == true;

    private bool IsCredentialAvailable(string? providerId) =>
        _sharedState.Providers.FirstOrDefault(provider => provider.Id == providerId) is
        {
            Origin: ProviderOrigin.LocalTesting or ProviderOrigin.External
        } provider
            ? provider.Auth?.Mode == ProviderAuthMode.None || _sharedState.TryGetProviderSecret(providerId!, out _)
            : (IsDebugBuild && MockCredentialToggle.IsChecked == true) || _sharedState.HasConfiguredCredential(providerId);

    private ProviderCatalogEntry? GetProvider(string? modelId)
    {
        var providerId = ResolveProviderId(modelId);
        return _sharedState.Providers.FirstOrDefault(provider => provider.Id == providerId);
    }

    private void OnSessionCapsuleClick(object? sender, RoutedEventArgs e)
    {
        switch (_session.State)
        {
            case SessionState.Idle:
                BeginSessionPreflight();
                break;
            case SessionState.Active:
                BeginStopSession();
                break;
        }
    }

    private async void BeginSessionPreflight(
        bool forceMissingCredential = false,
        bool triggeredFromBackground = false,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        SetDebugStateSwitcherMessage(null);
        _providerFailure = null;
        _connectionTimer.Stop();
        _stopTimer.Stop();
        var captureSource = _sharedState.Settings.CaptureSource;
        _selectedSource = captureSource;
        var modelId = EffectiveSelectedModelId;
        var providerId = ResolveProviderId(modelId);
        var credentialAvailable = !forceMissingCredential && IsCredentialAvailable(providerId);
        var microphoneEnabled = GetProvider(modelId)?.Origin is not (ProviderOrigin.LocalTesting or ProviderOrigin.External) && MockMicrophoneEnabled;
        var outcome = _session.BeginPreflight(
            modelId,
            credentialAvailable,
            captureSource,
            microphoneEnabled,
            DateTimeOffset.UtcNow);

        var restoreForSetup = BackgroundShortcutPolicy.ShouldRestoreMainWindowForPreflight(outcome, triggeredFromBackground);
        switch (outcome)
        {
            case SessionPreflightOutcome.ApiSetupRequired:
                SetDebugStateSwitcherMessage("Preflight stayed Idle. Open Set up API key to configure a key for this provider.");
                if (restoreForSetup)
                {
                    _ownerWindow?.ShellActions.OpenMainWindow();
                    _navigate("Home");
                }

                RenderSessionState();
                await OpenSettingsApiSetupAsync(providerId);
                return;
            case SessionPreflightOutcome.ModelSelectionRequired:
                SetDebugStateSwitcherMessage("Preflight stayed Idle. Choose a default model before continuing.");
                if (restoreForSetup)
                {
                    _ownerWindow?.ShellActions.OpenMainWindow();
                }

                _navigate("Model");
                break;
        }

        if (_session.State is SessionState.Preflight or SessionState.SelectingSource)
        {
            await ResolveAndContinueSourceSelectionAsync(
                captureSource,
                microphoneEnabled,
                returnFocusTo: StartSessionButton,
                standaloneFromBackground: triggeredFromBackground,
                currentWorkingWindow: currentWorkingWindow);
            return;
        }

        RenderSessionState();
    }

    private void OnWindowSourceClick(object? sender, RoutedEventArgs e)
    {
        _selectedSource = CaptureSource.Window;
        UpdateSourceSelection();
    }

    private void OnFullScreenSourceClick(object? sender, RoutedEventArgs e)
    {
        _selectedSource = CaptureSource.FullScreen;
        UpdateSourceSelection();
    }

    private void UpdateSourceSelection()
    {
        SetSelected(WindowSourceButton, _selectedSource == CaptureSource.Window);
        SetSelected(FullScreenSourceButton, _selectedSource == CaptureSource.FullScreen);
        Avalonia.Automation.AutomationProperties.SetName(
            WindowSourceButton,
            _selectedSource == CaptureSource.Window ? "Capture a Window, selected source" : "Select Capture a Window");
        Avalonia.Automation.AutomationProperties.SetName(
            FullScreenSourceButton,
            _selectedSource == CaptureSource.FullScreen ? "Capture full Screen, selected source" : "Select Capture full Screen");
        SourceSelectionDetails.Text = _selectedSource switch
        {
            CaptureSource.Window => "Select Continue to choose an open application window to share.",
            CaptureSource.FullScreen => "Automatically targets the Windows Main monitor (primary display) with no monitor chooser.",
            _ => string.Empty
        };
    }

    private async void OnContinueSourceClick(object? sender, RoutedEventArgs e) =>
        await ResolveAndContinueSourceSelectionAsync(
            _selectedSource,
            MockMicrophoneEnabled,
            returnFocusTo: _firstRecoveryAction ?? StartSessionButton);

    private async Task ResolveAndContinueSourceSelectionAsync(
        CaptureSource source,
        bool microphoneEnabled,
        Control returnFocusTo,
        bool standaloneFromBackground = false,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        if (source == CaptureSource.FullScreen)
        {
            await ContinueFromSourceSelectionAsync(
                CaptureSource.FullScreen,
                microphoneEnabled,
                windowTarget: null,
                standaloneFromBackground: standaloneFromBackground);
            return;
        }

        RenderSessionState();
        var selectedWindow = await ShowWindowPickerModalAsync(returnFocusTo, standaloneFromBackground, currentWorkingWindow);
        if (selectedWindow is null)
        {
            if (_session.State is SessionState.SelectingSource or SessionState.ReselectingSource)
            {
                _session.CancelSourceSelection();
                RenderSessionState();
                if (!standaloneFromBackground)
                {
                    if (_session.State == SessionState.Interrupted)
                    {
                        FocusFirstRecoveryAction();
                    }
                    else
                    {
                        returnFocusTo.Focus();
                    }
                }
            }

            return;
        }

        await ContinueFromSourceSelectionAsync(
            CaptureSource.Window,
            microphoneEnabled,
            selectedWindow,
            standaloneFromBackground,
            currentWorkingWindow);
    }

    private async Task<OpenWindowCandidate?> ShowWindowPickerModalAsync(
        Control returnFocusTo,
        bool standaloneFromBackground = false,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        var mainWindow = _ownerWindow ?? TopLevel.GetTopLevel(this) as MainWindow;
        if (mainWindow is not null)
        {
            if (standaloneFromBackground)
            {
                return await mainWindow.ShowStandaloneModalDialogAsync<OpenWindowCandidate?>(
                    () => new WindowPickerDialog(_windowPickerService, currentWorkingWindow),
                    static (dialog, referenceWindow) => ((WindowPickerDialog)dialog).ShowStandaloneAsync(referenceWindow),
                    suppressedResult: null);
            }

            return await mainWindow.ShowModalDialogAsync<OpenWindowCandidate?>(
                _ => new WindowPickerDialog(_windowPickerService, currentWorkingWindow),
                suppressedResult: null,
                returnFocusTo: returnFocusTo);
        }

        if (TopLevel.GetTopLevel(this) is Window owner)
        {
            return await new WindowPickerDialog(_windowPickerService, currentWorkingWindow).ShowDialog<OpenWindowCandidate?>(owner);
        }

        return null;
    }

    private async Task ContinueFromSourceSelectionAsync(
        CaptureSource source,
        bool microphoneEnabled,
        OpenWindowCandidate? windowTarget = null,
        bool standaloneFromBackground = false,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        var selectionState = _session.State;
        if (_shellClosed || selectionState is not (SessionState.Preflight or SessionState.SelectingSource or SessionState.ReselectingSource))
        {
            return;
        }

        using var pickerLease = windowTarget is null
            ? null
            : await _windowPickerService.DrainPendingWorkAsync(PickerDrainTimeout);
        if (_shellClosed || _session.State != selectionState)
        {
            return;
        }

        if (windowTarget is not null &&
            (pickerLease is null || !IsSelectedWindowAvailable(windowTarget)))
        {
            FailWindowSelection();
            return;
        }

        _selectedSource = source;
        if (_session.ChooseSource(source, microphoneEnabled, windowTarget, FocusBeforeWindowLock))
        {
            var restoreForFullScreenDisclosure = standaloneFromBackground && source == CaptureSource.FullScreen;
            if (restoreForFullScreenDisclosure)
            {
                _ownerWindow?.ShellActions.OpenMainWindow();
                _navigate("Home");
            }

            RenderSessionState();
            var standaloneDisclosure = standaloneFromBackground && !restoreForFullScreenDisclosure;
            var confirmed = await ShowProviderDisclosureAsync(_session.CurrentDisclosure!, standaloneDisclosure);
            if (_shellClosed || _session.State != SessionState.Disclosure)
            {
                return;
            }

            if (!confirmed)
            {
                _session.CancelDisclosure();
                RenderSessionState();
                if (!standaloneDisclosure)
                {
                    if (_session.State == SessionState.Interrupted)
                    {
                        FocusFirstRecoveryAction();
                    }
                    else
                    {
                        StartSessionButton.Focus();
                    }
                }

                return;
            }

            if (windowTarget is not null && !IsSelectedWindowAvailable(windowTarget))
            {
                FailWindowSelection();
                return;
            }

            _session.ConfirmDisclosure(FocusBeforeWindowLock);
        }

        BeginMockConnection();
        if (!standaloneFromBackground)
        {
            CancelConnectionButton.Focus();
        }

        void FocusBeforeWindowLock(OpenWindowCandidate selectedWindow)
        {
            var targetHandle = PostSelectionFocusPolicy.ResolveTargetHandle(
                _sharedState.Settings.FocusSharedWindowOnStart,
                selectedWindow.Handle,
                currentWorkingWindow?.Handle);
            if (targetHandle is { } handle)
            {
                var processId = handle == selectedWindow.Handle ? selectedWindow.ProcessId : currentWorkingWindow?.ProcessId ?? 0;
                _ = _windowPickerService.TryFocusWindow(handle, processId);
            }
        }

        void FailWindowSelection()
        {
            _session.FailSource(pickerLease is null ? SessionFailureCode.SourceUnavailable : SessionFailureCode.CaptureSourceLost);
            RenderSessionState();
            if (!standaloneFromBackground)
            {
                FocusFirstRecoveryAction();
            }
        }
    }

    private bool IsSelectedWindowAvailable(OpenWindowCandidate target) =>
        target.ProcessId > 0 && _windowPickerService.ValidateWindowIntegrity(target.Handle, target.ProcessId);

    private Task<bool> ShowProviderDisclosureAsync(ProviderDisclosureContext context, bool standaloneFromBackground)
    {
        var mainWindow = _ownerWindow ?? TopLevel.GetTopLevel(this) as MainWindow;
        if (mainWindow is not null)
        {
            return standaloneFromBackground
                ? mainWindow.ShowStandaloneModalDialogAsync<bool>(
                    () => new ProviderDisclosureDialog(context),
                    static (dialog, referenceWindow) => ((ProviderDisclosureDialog)dialog).ShowStandaloneAsync(referenceWindow),
                    suppressedResult: false)
                : mainWindow.ShowModalDialogAsync<bool>(
                    _ => new ProviderDisclosureDialog(context),
                    suppressedResult: false,
                    returnFocusTo: StartSessionButton);
        }

        return TopLevel.GetTopLevel(this) is Window owner
            ? new ProviderDisclosureDialog(context).ShowDialog<bool>(owner)
            : Task.FromResult(false);
    }

    private void BeginMockConnection()
    {
        _connectionTimer.Stop();
        RenderSessionState();
        _connectionTimer.Start();
    }

    private async void OnMockConnectionElapsed(object? sender, EventArgs e)
    {
        _connectionTimer.Stop();
        if (_session.State != SessionState.Connecting)
        {
            return;
        }

        if (!_session.ValidateLockedWindowIntegrity(_windowPickerService.ValidateWindowIntegrity, DateTimeOffset.UtcNow))
        {
            SyncActiveTimerState();
            RenderSessionState();
            return;
        }

        if (!_session.IsDebugPreview && _screenCapture is { } capture)
        {
            using var startup = new CancellationTokenSource();
            var previousStartup = _startupFinished;
            var finished = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _captureStartup = startup;
            _startupFinished = finished.Task;
            try
            {
                await Task.WhenAll(previousStartup, _captureShutdown, _providerShutdown);
                if (startup.IsCancellationRequested || _shellClosed)
                {
                    return;
                }

                if (_usesLiveCapture)
                {
                    SessionOverlayWindow.CloseAllOpenOverlays();
                }

                _providerFailure = null;
                var model = _sharedState.FindInstalledModel(_session.SelectedModelId);
                var provider = GetProvider(_session.SelectedModelId);
                if (model is null || provider is null)
                {
                    _session.FailConnection();
                    return;
                }

                var adapter = _protocolAdapters is { } registry && registry.TryResolve(provider, model, out var resolved)
                    ? resolved : null;
                if ((provider.Origin == ProviderOrigin.LocalTesting && (!_usesLiveCapture || adapter?.IsLive != true)) ||
                    (provider.Origin == ProviderOrigin.External && (adapter is null || (adapter.IsLive && !_usesLiveCapture))))
                {
                    _providerFailure = "This provider requires a supported Windows capture source and a registered adapter.";
                    _session.FailConnection();
                    return;
                }

                ModelSessionStartRequest? request = null;
                var supportsMicrophone = adapter is { IsLive: true, SupportsLiveAudio: true } &&
                                         model.Capabilities?.Contains("Live audio", StringComparer.OrdinalIgnoreCase) == true;
                if (adapter?.IsLive == true)
                {
                    if (!_sharedState.HasAcknowledgedModelDisclosure(model.QualifiedId))
                    {
                        _providerFailure = "Review the current provider disclosure before starting again. Nothing was shared.";
                        _session.FailConnection();
                        return;
                    }

                    _sharedState.TryGetProviderSecret(provider.Id, out var secret);
                    var settings = _sharedState.Settings;
                    var options = settings.ModelOptions?.GetValueOrDefault(model.QualifiedId)
                        ?? System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
                    request = new(provider, model, secret, settings.SelectedModelId == model.QualifiedId
                        ? settings.ExtendedThinkingLevel : model.DefaultExtendedThinkingLevel, false, options);
                    _liveModel = LiveModelSession.Create(adapter, provider.DisplayName, _audioPlayback,
                        supportsMicrophone ? _audioCapture : null);
                }

                var activated = await _session.TryActivateCaptureAsync(capture, _liveModel, request, startup.Token);
                if (startup.IsCancellationRequested || _shellClosed)
                {
                    return;
                }

                if (!activated)
                {
                    StopCapture();
                    if (_session.Failure == SessionFailureCode.CredentialRequired)
                    {
                        await OpenSettingsApiSetupAsync(provider.Id);
                    }
                }
                else if (_session.State == SessionState.Active)
                {
                    if (_liveModel is { } live)
                    {
                        live.Disconnected += OnLiveModelDisconnected;
                        live.StreamingStarted += OnLiveStreamingStarted;
                        live.AudioStateChanged += OnLiveAudioStateChanged;
                        live.StartForwarding(capture);
                        if (supportsMicrophone && _sharedState.Settings.DefaultMicrophoneOn)
                        {
                            live.SetMicrophoneEnabled(true);
                        }

                        RefreshLiveReply();
                    }

                    if (_usesLiveCapture)
                    {
                        _ownerWindow?.ShellActions.EnsureMainWindowVisibleIfNoTray();
                    }
                }
            }
            finally
            {
                finished.SetResult();
                if (ReferenceEquals(_captureStartup, startup))
                {
                    _captureStartup = null;
                }

                SyncActiveTimerState();
                RenderSessionState();
            }

            return;
        }
        _session.CompleteMockConnection(DateTimeOffset.UtcNow);
        SyncActiveTimerState();
        RenderSessionState();
    }

    private void StopCapture()
    {
        _captureStartup?.Cancel();
        _captureStartup = null;
        if (_liveModel is { } live)
        {
            live.Disconnected -= OnLiveModelDisconnected;
            live.StreamingStarted -= OnLiveStreamingStarted;
            live.AudioStateChanged -= OnLiveAudioStateChanged;
            _liveModel = null;
            _providerShutdown = live.StopAsync();
            LivePromptInput.Clear();
            LiveReplyText.Text = null;
            LiveInteractionText.Text = null;
            LiveAudioNotice.Text = null;
        }

        if (_screenCapture is { } capture && _captureShutdown.IsCompleted)
        {
            _captureShutdown = StopCaptureAsync(capture);
        }
    }

    private static async Task StopCaptureAsync(IScreenCaptureService capture)
    {
        try
        {
            await capture.StopAsync().ConfigureAwait(false);
        }
        catch (Exception error)
        {
            System.Diagnostics.Debug.WriteLine($"DeskMate capture stop failed: HRESULT 0x{error.HResult:X8}.");
        }
    }

    public void TriggerSessionShortcut(
        bool triggeredFromBackground = false,
        OpenWindowCandidate? currentWorkingWindow = null)
    {
        if (_session.State == SessionState.Idle)
        {
            BeginSessionPreflight(
                triggeredFromBackground: triggeredFromBackground,
                currentWorkingWindow: currentWorkingWindow);
            return;
        }

        StopSessionFromShell();
    }

    /// <summary>
    /// Shared Stop Session execution entry point used by Home's Stop Session button,
    /// the global shortcut, the overlay ContextMenu, and the future tray action.
    /// </summary>
    public bool StopSessionFromShell()
    {
        if (!CanStopCurrentSession)
        {
            return false;
        }

        switch (_session.State)
        {
            case SessionState.Connecting:
                CancelConnecting();
                return true;
            case SessionState.Active:
            case SessionState.Interrupted:
                BeginStopSession();
                return true;
            default:
                return false;
        }
    }

    private void OnCancelConnectionClick(object? sender, RoutedEventArgs e) => StopSessionFromShell();

    private void CancelConnecting()
    {
        _connectionTimer.Stop();
        StopCapture();
        _session.CancelConnecting();
        RenderSessionState();
        if (_session.State == SessionState.Idle)
        {
            StartSessionButton.Focus();
        }
        else if (_session.State == SessionState.Interrupted)
        {
            FocusFirstRecoveryAction();
        }
    }

    private void OnStopSessionClick(object? sender, RoutedEventArgs e) => StopSessionFromShell();

    private void BeginStopSession()
    {
        _activeTimer.Stop();
        _connectionTimer.Stop();
        StopCapture();
        _session.BeginStopping(DateTimeOffset.UtcNow);
        RenderSessionState();
        _stopTimer.Start();
    }

    private void OnStopAnimationElapsed(object? sender, EventArgs e)
    {
        _stopTimer.Stop();
        if (_session.State == SessionState.Stopping)
        {
            _session.CompleteStopping();
            RenderSessionState();
            _ownerWindow?.ShellActions.EnsureMainWindowVisibleIfNoTray();
            if (_ownerWindow is null || _ownerWindow.IsVisible)
            {
                StartSessionButton.Focus();
            }
        }
    }

    private void OnActiveTimerTick(object? sender, EventArgs e)
    {
        if (_session.State == SessionState.Active)
        {
            ActiveTimerText.Text = FormatElapsed(_session.ActiveElapsed(DateTimeOffset.UtcNow));
            RefreshLiveReply();
            RefreshLiveAudio();
        }
        else
        {
            _activeTimer.Stop();
        }
    }

    internal string? StreamingProviderName => _liveModel?.StreamingProviderName;
    internal bool? LiveMicrophoneEnabled => _session.State == SessionState.Active
        ? _liveModel?.GetAudioSnapshot().MicrophoneEnabled : null;

    private void OnLiveStreamingStarted(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(sender, _liveModel) && _session.State == SessionState.Active)
            {
                SessionStateChanged?.Invoke(this, EventArgs.Empty);
            }
        });

    private void OnLiveModelDisconnected(object? sender, string message) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!ReferenceEquals(sender, _liveModel) || _session.State != SessionState.Active)
            {
                return;
            }

            _providerFailure = message;
            _session.Interrupt(SessionFailureCode.ProviderDisconnected, DateTimeOffset.UtcNow);
            RefreshAfterLockedWindowLoss();
        });

    private void OnSendLivePromptClick(object? sender, RoutedEventArgs e) => SendLivePrompt();

    private void OnLivePromptKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && (e.KeyModifiers & (KeyModifiers.Shift | KeyModifiers.Control | KeyModifiers.Alt)) == 0)
        {
            e.Handled = true;
            SendLivePrompt();
        }
    }

    private void SendLivePrompt()
    {
        if (_session.State == SessionState.Active && LivePromptInput.Text is { } text &&
            _liveModel?.TrySendPrompt(text.Trim()) == true)
        {
            LivePromptInput.Clear();
            LivePromptInput.Focus();
            RefreshLiveReply();
        }
    }

    private void OnLiveMicrophoneClick(object? sender, RoutedEventArgs e)
    {
        if (_session.State == SessionState.Active && _liveModel is { } live)
        {
            live.SetMicrophoneEnabled(!live.GetAudioSnapshot().MicrophoneEnabled);
        }
    }

    private async void OnLiveMicrophoneSettingsClick(object? sender, RoutedEventArgs e)
    {
        if (OperatingSystem.IsWindows() && TopLevel.GetTopLevel(this) is { } topLevel)
        {
            await topLevel.Launcher.LaunchUriAsync(new Uri("ms-settings:privacy-microphone"));
        }
    }

    private void OnLiveAudioStateChanged(object? sender, EventArgs e) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (ReferenceEquals(sender, _liveModel) && _session.State == SessionState.Active)
            {
                RefreshLiveAudio();
                SessionStateChanged?.Invoke(this, EventArgs.Empty);
            }
        });

    private void RefreshLiveAudio()
    {
        if (_liveModel?.GetAudioSnapshot() is not { } audio)
        {
            return;
        }

        LiveMicrophoneButton.IsVisible = audio.CanEnableMicrophone;
        LiveMicrophoneButton.Content = audio.MicrophoneEnabled ? "Mute microphone" : "Unmute microphone";
        LiveMicrophoneDisclosure.IsVisible = audio.CanEnableMicrophone;
        LiveAudioNotice.Text = audio.MicrophoneNotice ?? (audio.PlaybackUnavailable
            ? "Voice playback unavailable. Replies will appear as text." : null);
        LiveAudioNotice.IsVisible = LiveAudioNotice.Text is not null;
        LiveMicrophoneSettings.IsVisible = OperatingSystem.IsWindows() && audio.MicrophoneNotice is not null;
        if (_session.CurrentDisclosure is { } context)
        {
            ActiveStateDetails.Text = $"{context.SourceLabel} · Shared with {context.ProviderName} · Microphone {(audio.MicrophoneEnabled ? "On" : "Off")}";
            LiveMicrophoneDisclosure.Text = $"While unmuted, microphone audio is sent to {context.ProviderName}.";
        }
    }

    private void RefreshLiveReply()
    {
        if (_liveModel?.GetReplySnapshot() is not { } reply)
        {
            return;
        }

        LiveInteractionText.Text = reply.Status switch
        {
            ModelInteractionStatus.Listening => "Listening",
            ModelInteractionStatus.InProgress => "Thinking…",
            ModelInteractionStatus.Speaking => "Responding",
            _ => "Ready"
        };
        if (LiveReplyText.Text != reply.Text)
        {
            LiveReplyText.Text = reply.Text;
        }
    }

    internal void RefreshAfterLockedWindowLoss()
    {
        _connectionTimer.Stop();
        StopCapture();
        SyncActiveTimerState();
        RenderSessionState();
        if (_usesLiveCapture)
        {
            _ownerWindow?.ShellActions.EnsureMainWindowVisibleIfNoTray();
        }
    }

    private void OnCancelSourceClick(object? sender, RoutedEventArgs e)
    {
        _session.CancelSourceSelection();
        RenderSessionState();
        if (_session.State == SessionState.Idle)
        {
            StartSessionButton.Focus();
        }
        else if (_session.State == SessionState.Interrupted)
        {
            FocusFirstRecoveryAction();
        }
    }

    private async void OnRecoveryPrimaryClick(string action)
    {
        switch (action)
        {
            case "setup-api":
                SetDebugStateSwitcherMessage("Opened Set up API key. The session preview makes no provider requests.");
                await OpenSettingsApiSetupAsync(ResolveProviderId(
                    _session.State == SessionState.Interrupted ? _session.SelectedModelId : EffectiveSelectedModelId));
                return;
            case "model":
                _navigate("Model");
                break;
            case "retry-initial":
                _session.ClearIdleFailure();
                BeginSessionPreflight();
                return;
            case "retry-resume":
                await RetryAndResumeAsync();
                return;
            case "choose-source":
                _session.BeginSourceReselection();
                _selectedSource = _session.SelectedSource;
                UpdateSourceSelection();
                RenderSessionState();
                WindowSourceButton.Focus();
                return;
            case "stop":
                BeginStopSession();
                return;
            case "cancel-idle":
                _session.ClearIdleFailure();
                SetDebugStateSwitcherMessage(null);
                break;
        }

        RenderSessionState();
    }

    private async Task OpenSettingsApiSetupAsync(string? preferredProviderId = null)
    {
        var mainWindow = _ownerWindow ?? TopLevel.GetTopLevel(this) as MainWindow;
        var returnFocusTarget = _firstRecoveryAction ?? StartSessionButton;
        bool saved;
        if (mainWindow is not null)
        {
            if (!mainWindow.IsVisible || mainWindow.WindowState == WindowState.Minimized)
            {
                mainWindow.ShellActions.OpenMainWindow();
            }

            saved = await mainWindow.ShowModalDialogAsync<bool>(
                _ => new ApiKeySetupDialog(_sharedState, preferredProviderId, startInAddMode: true),
                suppressedResult: false,
                returnFocusTo: returnFocusTarget);
        }
        else if (TopLevel.GetTopLevel(this) is Window owner)
        {
            saved = await new ApiKeySetupDialog(_sharedState, preferredProviderId, startInAddMode: true).ShowDialog<bool>(owner);
        }
        else
        {
            return;
        }

        var activeProviderId = preferredProviderId ?? ResolveProviderId(EffectiveSelectedModelId);
        if (saved && IsCredentialAvailable(activeProviderId))
        {
            if (_session.State == SessionState.Idle && _session.Failure == SessionFailureCode.CredentialRequired)
            {
                _session.ClearIdleFailure();
            }

            SetDebugStateSwitcherMessage("Provider key configured. Select Start Session to continue.");
            RenderSessionState();
            StartSessionButton.Focus();
            return;
        }

        RenderSessionState();
        (_firstRecoveryAction ?? StartSessionButton).Focus();
    }

    private async Task RetryAndResumeAsync()
    {
        var target = _session.SelectedWindowTarget;
        if (GetProvider(_session.SelectedModelId) is { Origin: ProviderOrigin.LocalTesting or ProviderOrigin.External } provider)
        {
            if (!IsCredentialAvailable(provider.Id))
            {
                await OpenSettingsApiSetupAsync(provider.Id);
                return;
            }

            if (_session.CurrentDisclosure is null || !_sharedState.HasAcknowledgedModelDisclosure(_session.SelectedModelId!))
            {
                var source = _session.SelectedSource;
                _session.BeginSourceReselection();
                await ContinueFromSourceSelectionAsync(source, false, target);
                return;
            }
        }

        var needsDrain = target is not null && !_session.CaptureScopeGuard.IsWindowLocked;
        using var pickerLease = needsDrain ? await _windowPickerService.DrainPendingWorkAsync(PickerDrainTimeout) : null;
        if (_shellClosed || _session.State != SessionState.Interrupted ||
            !ReferenceEquals(_session.SelectedWindowTarget, target))
        {
            return;
        }

        if (needsDrain && (pickerLease is null || !IsSelectedWindowAvailable(target!)))
        {
            _session.BeginSourceReselection();
            _session.FailSource(pickerLease is null ? SessionFailureCode.SourceUnavailable : SessionFailureCode.CaptureSourceLost);
            RenderSessionState();
            FocusFirstRecoveryAction();
            return;
        }

        _session.RetryAndResume();
        BeginMockConnection();
        CancelConnectionButton.Focus();
    }

    private Control BuildRecoveryCard()
    {
        _firstRecoveryAction = null;
        var (iconKey, title, message, actions) = _session.Failure switch
        {
            SessionFailureCode.CredentialRequired when _session.State == SessionState.Interrupted => (
                "IconKey",
                "Set up a provider key",
                "The session stays paused until a provider key is available.",
                new[] { ("Set up API key", "setup-api", true), ("Retry & Resume", "retry-resume", false), ("Stop Session", "stop", false) }),
            SessionFailureCode.CredentialRequired => (
                "IconKey",
                "Set up a provider key",
                IsDebugBuild
                    ? "A provider credential is required before a session can start. This mock stays in Idle and does not open a source picker or contact a provider."
                    : "Set up a provider key before starting.",
                new[] { ("Set up API key", "setup-api", false) }),
            SessionFailureCode.ModelRequired => (
                "IconModel",
                "Choose a model first",
                "Select a default model in the Model section before starting a session.",
                new[] { ("Choose Model", "model", false) }),
            SessionFailureCode.PermissionDenied when _session.State == SessionState.Interrupted => (
                "IconMockShieldAlert",
                "Capture permission denied",
                "Windows did not grant capture access. The session remains paused.",
                new[] { ("Choose Source", "choose-source", true), ("Stop Session", "stop", false) }),
            SessionFailureCode.PermissionDenied => (
                "IconMockShieldAlert",
                "Capture permission denied",
                "Windows did not grant capture access. No session started.",
                new[] { ("Try Again", "retry-initial", true), ("Cancel · Home", "cancel-idle", false) }),
            SessionFailureCode.SourceUnavailable when _session.State == SessionState.Interrupted => (
                "IconMockShieldAlert",
                "Source or permission unavailable",
                "The session remains paused. Choose a source to try again.",
                new[] { ("Choose Source", "choose-source", true), ("Stop Session", "stop", false) }),
            SessionFailureCode.SourceUnavailable => (
                "IconMockShieldAlert",
                "Capture source unavailable",
                _session.SelectedSource == CaptureSource.Window
                    ? "Restore the selected window and try again. No session started."
                    : "Check that the Windows Main display is available, then try again. No session started.",
                new[] { ("Try Again", "retry-initial", true), ("Cancel · Home", "cancel-idle", false) }),
            SessionFailureCode.ConnectionFailed when _session.State == SessionState.Interrupted => (
                "IconLinkOff",
                "Could not resume connection",
                _providerFailure ?? "The retry failed. The logical session remains paused, active time is preserved, and no content was sent.",
                new[] { ("Retry & Resume", "retry-resume", true), ("Stop Session", "stop", false) }),
            SessionFailureCode.ConnectionFailed => (
                "IconLinkOff",
                "Could not connect",
                _providerFailure ?? "DeskMate couldn’t connect. Check the provider key, model access, and quota, then try again. Nothing was shared.",
                new[] { ("Retry", "retry-initial", true), ("Cancel · Home", "cancel-idle", false) }),
            SessionFailureCode.ProviderDisconnected => (
                "IconPauseCircle",
                "Connection interrupted",
                _providerFailure is { } providerFailure
                    ? $"{providerFailure} Sharing is paused. Use Retry & Resume to reconnect."
                    : "The logical session is retained. Media is stopped, active time is paused, and DeskMate will not reconnect automatically.",
                new[] { ("Retry & Resume", "retry-resume", true), ("Stop Session", "stop", false) }),
            SessionFailureCode.CaptureSourceLost when _session.State == SessionState.Interrupted => (
                "IconMonitorX",
                "Capture source lost",
                "The selected source is no longer available. The session is paused and no source switch or content send happens automatically.",
                new[] { ("Choose Source", "choose-source", true), ("Stop Session", "stop", false) }),
            SessionFailureCode.CaptureSourceLost => (
                "IconMonitorX",
                "Selected source unavailable",
                "The chosen source closed or changed before the session connected. Choose a source to try again.",
                new[] { ("Choose Source", "retry-initial", true), ("Cancel · Home", "cancel-idle", false) }),
            SessionFailureCode.RecoveryCancelled => (
                "IconMockShieldAlert",
                "Session still paused",
                _session.Notice ?? "Recovery was cancelled. No new source was confirmed and the active timer remains paused.",
                new[] { ("Choose Source", "choose-source", true), ("Stop Session", "stop", false) }),
            _ => (string.Empty, string.Empty, string.Empty, Array.Empty<(string, string, bool)>())
        };

        if (title.Length == 0)
        {
            return new Border { IsVisible = false };
        }

        var icon = CreateIcon(iconKey);
        var content = new StackPanel { Spacing = 10 };
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("30,*"), ColumnSpacing = 10 };
        heading.Children.Add(icon);
        var headingText = new StackPanel
        {
            Spacing = 4,
            Children =
            {
                new TextBlock { Text = title, FontSize = 16, FontWeight = Avalonia.Media.FontWeight.SemiBold },
                new TextBlock { Text = message, FontSize = 12, Foreground = Brush("SecondaryTextBrush"), TextWrapping = TextWrapping.Wrap }
            }
        };
        Grid.SetColumn(headingText, 1);
        heading.Children.Add(headingText);
        content.Children.Add(heading);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 10 };
        foreach (var (label, action, primary) in actions)
        {
            var button = new Button
            {
                Content = label,
                Classes = { primary ? "phase-primary" : "phase-secondary", "card-action" }
            };
            Avalonia.Automation.AutomationProperties.SetName(button, label);
            button.Click += (_, _) => OnRecoveryPrimaryClick(action);
            buttons.Children.Add(button);
        }

        _firstRecoveryAction = buttons.Children.OfType<Button>().FirstOrDefault();
        content.Children.Add(buttons);
        return new Border { Classes = { "recovery-card" }, Child = content };
    }

    private void FocusFirstRecoveryAction() => _firstRecoveryAction?.Focus();

    private Path CreateIcon(string resourceKey)
    {
        var geometry = resourceKey == "IconMockShieldAlert"
            ? LucideIcon.GetOrParseGeometry("IconMockShieldAlert", ShieldAlertPathData)
            : Avalonia.Application.Current?.TryFindResource(resourceKey, out var resource) == true && resource is Geometry found
                ? found
                : null;
        return new Path
        {
            Data = geometry,
            Width = 24,
            Height = 24,
            Fill = Brushes.Transparent,
            Stroke = Brush(resourceKey is "IconMockShieldAlert" or "IconMonitorX" or "IconLinkOff" ? "WarningBrush" : "SecondaryTextBrush"),
            StrokeThickness = 2,
            StrokeLineCap = PenLineCap.Round,
            StrokeJoin = PenLineJoin.Round,
            VerticalAlignment = VerticalAlignment.Top,
            HorizontalAlignment = HorizontalAlignment.Center
        };
    }

    private void OnToggleStateSwitcherClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        var opening = !StateSwitcherPanel.IsVisible;
        StateSwitcherPanel.IsVisible = opening;
        if (opening)
        {
            WindowMotion.AnimatePanelEnter(StateSwitcherPanel, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
        }

        StateSwitcherToggle.Content = StateSwitcherPanel.IsVisible ? "Close mock states" : "Mock states";
        Avalonia.Automation.AutomationProperties.SetName(
            StateSwitcherToggle,
            StateSwitcherPanel.IsVisible ? "Close mock session state review panel" : "Open mock session state review panel");
#endif
    }

    private void OnMockOverlayUnavailableChanged(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        SynchronizeOverlay(_session.State == SessionState.Active);
#endif
    }

    private void OnPreviewMissingCredentialClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = false;
        BeginSessionPreflight(forceMissingCredential: true);
        _stateSwitcherMessage = "Preview: missing credential · coordinator returned to Idle · Settings route requested.";
        RenderSessionState();
#endif
    }

    private void OnPreviewMissingModelClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        MockModelSelector.SelectedIndex = -1;
        BeginSessionPreflight();
        _stateSwitcherMessage = "Preview: missing model · coordinator returned to Idle · Model route requested.";
        RenderSessionState();
#endif
    }

    private void OnPreviewSourceFailureClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewSourceFailure(SelectedMockModelId, MockSource, MockMicrophoneEnabled, SessionFailureCode.PermissionDenied, DateTimeOffset.UtcNow);
        _stateSwitcherMessage = "Preview: source / permission failure · no OS prompt was opened.";
        RenderSessionState();
#endif
    }

    private void OnPreviewConnectionFailureClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewConnectionFailure(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _stateSwitcherMessage = "Preview: pre-active connection failure · no provider request or History record.";
        RenderSessionState();
#endif
    }

    private void OnPreviewConnectingClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewConnecting(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _stateSwitcherMessage = "Preview: Connecting · select Cancel to return to Idle.";
        RenderSessionState();
#endif
    }

    private void OnPreviewActiveClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewActive(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        StartActiveTimer();
        _stateSwitcherMessage = "Preview: mock Active · timer runs only in this local UI preview.";
        RenderSessionState();
#endif
    }

    private void OnPreviewProviderDisconnectClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewProviderDisconnect(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _activeTimer.Stop();
        _stateSwitcherMessage = "Preview: provider disconnect · logical session retained and active time paused.";
        RenderSessionState();
#endif
    }

    private void OnPreviewCaptureLossClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewCaptureLoss(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _activeTimer.Stop();
        _stateSwitcherMessage = "Preview: capture source lost · no source was changed automatically.";
        RenderSessionState();
#endif
    }

    private void OnPreviewFailedResumeClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewFailedResume(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _activeTimer.Stop();
        _stateSwitcherMessage = "Preview: resume failed · session remains Interrupted and active time remains paused.";
        RenderSessionState();
#endif
    }

    private void OnPreviewRecoverySourceFailureClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewRecoverySourceFailure(SelectedMockModelId, MockSource, MockMicrophoneEnabled, SessionFailureCode.SourceUnavailable, DateTimeOffset.UtcNow);
        _activeTimer.Stop();
        _stateSwitcherMessage = "Preview: recovery source failed · session remains Interrupted and active time remains paused.";
        RenderSessionState();
#endif
    }

    private void OnPreviewCancelRecoveryClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = true;
        _session.PreviewCancelledRecovery(SelectedMockModelId, MockSource, MockMicrophoneEnabled, DateTimeOffset.UtcNow);
        _stateSwitcherMessage = "Preview: source recovery cancelled · session remains Interrupted with paused time.";
        RenderSessionState();
#endif
    }

    private void OnResetMockSessionClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        ResetForDebugPreview();
        MockCredentialToggle.IsChecked = false;
        _stateSwitcherMessage = "Mock session state reset to Idle.";
        RenderSessionState();
#endif
    }

#if DEBUG
    private void ResetForDebugPreview()
    {
        _connectionTimer.Stop();
        _activeTimer.Stop();
        _stopTimer.Stop();
        StopCapture();
        _session.ResetPreview(DateTimeOffset.UtcNow);
        MockModelSelector.SelectedIndex = MockModelSelector.Items.Count > 0 ? 0 : -1;
        MockSourceSelector.SelectedIndex = 0;
        MockMicrophoneToggle.IsChecked = false;
    }

    private void StartActiveTimer()
    {
        SyncActiveTimerState();
    }
#endif

    private void RenderSessionState()
    {
        var state = _session.State;
        var wasSourceVisible = SourceSelectionPanel.IsVisible;
        var wasGuidanceVisible = SessionGuidancePanel.IsVisible;
        var wasRecoveryVisible = RecoveryCardHost.IsVisible;
        var previousFailure = _lastRenderedRecoveryFailure;
        var previousState = _lastRenderedRecoveryState;

        SynchronizeOverlay(state == SessionState.Active);
        StartSessionButton.IsVisible = state is SessionState.Idle or SessionState.SelectingSource or SessionState.Disclosure or
            SessionState.Connecting or SessionState.Active or SessionState.Stopping;
        StartSessionButton.IsEnabled = !HomeViewLogic.ShouldSubdueHeroStartButton(state);
        IdleSessionContent.IsVisible = state is SessionState.Idle or SessionState.SelectingSource or SessionState.Disclosure;
        ConnectingSessionContent.IsVisible = state is SessionState.Connecting or SessionState.Stopping;
        ConnectingProgress.IsVisible = state == SessionState.Connecting;
        ConnectingProgress.IsIndeterminate = state == SessionState.Connecting;
        SetClass(StartSessionButton, "connecting", state is SessionState.Connecting or SessionState.Stopping);
        SetClass(ConnectingSpinner, "spinning", state is SessionState.Connecting or SessionState.Stopping);
        SessionCapsuleStatus.Text = state == SessionState.Stopping ? "Stopping…" : "Connecting…";
        ActiveSessionContent.IsVisible = state == SessionState.Active;
        IdleCaptureDisclaimer.IsVisible = state == SessionState.Idle;
        CancelConnectionButton.IsVisible = state == SessionState.Connecting;
        ActiveStateDetails.IsVisible = state == SessionState.Active;
        SourceSelectionPanel.IsVisible = state == SessionState.ReselectingSource;
        var liveSession = _usesLiveCapture && !_session.IsDebugPreview;
        var liveProvider = state == SessionState.Active && _liveModel is not null;
        SessionGuidancePanel.IsVisible = state == SessionState.Active && (!liveSession || liveProvider);
        SessionGuidanceSubtitle.Text = liveProvider ? _session.CurrentDisclosure?.ProviderName : "Session preview · No provider is connected.";
        SessionGuidanceExample.IsVisible = !liveProvider;
        SessionGuidanceMockBadge.IsVisible = !liveProvider && ShouldShowMockChrome(IsDebugBuild);
        LiveGuidance.IsVisible = liveProvider;
        RecoveryCardHost.Content = _session.Failure is null ? null : BuildRecoveryCard();
        RecoveryCardHost.IsVisible = _session.Failure is not null;
        _lastRenderedRecoveryFailure = _session.Failure;
        _lastRenderedRecoveryState = state;
        UpdateFlowPanelsHostVisibility();
        ActiveTimerText.Text = FormatElapsed(_session.ActiveElapsed(DateTimeOffset.UtcNow));
        if (_session.CurrentDisclosure is { } activeContext && state == SessionState.Active)
        {
            var liveDetails = $"{activeContext.SourceLabel} · Capturing locally · Stop in DeskMate or use your session shortcut.";
#if DEBUG
            if (liveSession && !string.IsNullOrWhiteSpace(SessionOverlayWindow.LastOverlayDebugStatus))
            {
                liveDetails = $"{liveDetails} · {SessionOverlayWindow.LastOverlayDebugStatus}";
            }
#endif
            ActiveStateDetails.Text = liveSession
                ? liveDetails
                : $"{activeContext.ProviderName} · {activeContext.ModelName} · {activeContext.SourceLabel} · Microphone {(activeContext.MicrophoneEnabled ? "On" : "Off")}";
        }
        if (liveProvider)
        {
            RefreshLiveAudio();
        }
        UpdateStartSessionAnnotations();
        SessionGuidanceScopeNotice.IsVisible = state == SessionState.Active && _session.SelectedSource == CaptureSource.Window;

        if (SourceSelectionPanel.IsVisible)
        {
            _selectedSource = _session.SelectedSource;
            UpdateSourceSelection();
            if (!wasSourceVisible)
            {
                WindowMotion.AnimatePanelEnter(SourceSelectionPanel, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
            }
        }

        if (SessionGuidancePanel.IsVisible && !wasGuidanceVisible)
        {
            WindowMotion.AnimatePanelEnter(SessionGuidancePanel, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
        }

        if (RecoveryCardHost.IsVisible &&
            RecoveryCardHost.Content is Visual recoveryVisual &&
            (!wasRecoveryVisible || previousFailure != _session.Failure || previousState != state))
        {
            WindowMotion.AnimatePanelEnter(recoveryVisual, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
        }

#if DEBUG
        var stateMessage = _stateSwitcherMessage ?? _session.Notice;
        StateSwitcherStatus.Text = stateMessage is null
            ? $"Coordinator state: {state}."
            : $"{stateMessage} · Coordinator state: {state}.";
#endif
        SessionStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateStartSessionAnnotations()
    {
        var state = _session.State;
        var shortcutGesture = _sharedState.Settings.Shortcut.ToString();
        var elapsed = _session.ActiveElapsed(DateTimeOffset.UtcNow);
        ToolTip.SetTip(StartSessionButton, _usesLiveCapture && state == SessionState.Idle
            ? $"Start local screen capture ({shortcutGesture})"
            : BuildStartSessionToolTip(state, shortcutGesture, IsDebugBuild && !_usesLiveCapture));
        Avalonia.Automation.AutomationProperties.SetName(
            StartSessionButton,
            BuildStartSessionAccessibleName(state, elapsed, shortcutGesture, IsDebugBuild && !_usesLiveCapture));
    }

    private void UpdateFlowPanelsHostVisibility() =>
        FlowPanelsHost.IsVisible = SourceSelectionPanel.IsVisible ||
                                   OverlayUnavailableNotice.IsVisible ||
                                   RecoveryCardHost.IsVisible;

    private void SynchronizeOverlay(bool active)
    {
        var isLiveCapture = _usesLiveCapture && !_session.IsDebugPreview;
        var platformAllowed = OverlayCaptureExclusionPolicy.ShouldAllowLiveCapturePlatform(
            RuntimeInformation.ProcessArchitecture,
            isDebugPreview: !isLiveCapture,
            allowUnverifiedArm64DebugOverride: OverlayCaptureExclusionPolicy.IsDebugArm64OverrideEnabled());

        var wasUnavailableVisible = OverlayUnavailableNotice.IsVisible;
        var unavailable = active && IsDebugBuild && MockOverlayUnavailableToggle.IsChecked == true;
        OverlayUnavailableNotice.IsVisible = unavailable;
        if (unavailable && !wasUnavailableVisible)
        {
            WindowMotion.AnimatePanelEnter(OverlayUnavailableNotice, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
        }

        UpdateFlowPanelsHostVisibility();
        if (!active || unavailable || (isLiveCapture && !platformAllowed))
        {
            var closingOverlay = _sessionOverlay;
            _sessionOverlay = null;
            if (closingOverlay is not null)
            {
                closingOverlay.Closed -= OnTrackedSessionOverlayClosed;
                if (isLiveCapture && !platformAllowed)
                {
                    closingOverlay.Close();
                }
                else
                {
                    _ = closingOverlay.CloseWithMotionAsync();
                }
            }

#if DEBUG
            SessionOverlayWindow.LastOverlayDebugStatus = !active
                ? null
                : unavailable
                    ? "overlay: mock-unavailable"
                    : RuntimeInformation.ProcessArchitecture == Architecture.X64 && !OverlayCaptureExclusionPolicy.IsX64Verified
                        ? "overlay: suppressed (x64-gate)"
                        : $"overlay: suppressed ({RuntimeInformation.ProcessArchitecture}-gate)";
#endif

            LogOverlaySync(isLiveCapture, platformAllowed, _sessionOverlay);
            return;
        }

        if (_sessionOverlay is { IsClosed: false, IsVisible: true } visibleOverlay)
        {
            LogOverlaySync(isLiveCapture, platformAllowed, visibleOverlay);
            return;
        }

        if (_sessionOverlay is { } staleOverlay)
        {
            staleOverlay.Closed -= OnTrackedSessionOverlayClosed;
            if (!staleOverlay.IsClosed)
            {
                staleOverlay.Close();
            }

            _sessionOverlay = null;
        }

        SessionOverlayWindow? createdOverlay = null;
        var owner = _ownerWindow ?? TopLevel.GetTopLevel(this) as Window;
        if (owner is not null)
        {
            var shellActions = (_ownerWindow ?? owner as MainWindow)?.ShellActions;
            createdOverlay = new SessionOverlayWindow(
                owner,
                isTemporaryPreview: false,
                stateStore: _sharedState,
                shellActions: shellActions,
                requireCaptureExclusion: isLiveCapture);
            createdOverlay.Closed += OnTrackedSessionOverlayClosed;
            _sessionOverlay = createdOverlay;
            createdOverlay.Show();
        }

        LogOverlaySync(isLiveCapture, platformAllowed, _sessionOverlay ?? createdOverlay);
    }

    private void OnTrackedSessionOverlayClosed(object? sender, EventArgs e)
    {
        if (sender is SessionOverlayWindow closedOverlay)
        {
            closedOverlay.Closed -= OnTrackedSessionOverlayClosed;
            if (ReferenceEquals(_sessionOverlay, closedOverlay))
            {
                _sessionOverlay = null;
            }
        }
    }

    [Conditional("DEBUG")]
    private static void LogOverlaySync(bool isLiveCapture, bool policyAllowed, SessionOverlayWindow? overlay)
    {
#if DEBUG
        var hwndPresent = overlay?.TryGetPlatformHandle()?.Handle is { } hwnd && hwnd != nint.Zero;
        Debug.WriteLine(
            $"DeskMate HomeView.SynchronizeOverlay: arch={RuntimeInformation.ProcessArchitecture}, isLiveCapture={isLiveCapture}, policyAllowed={policyAllowed}, hwndPresent={hwndPresent}, tryExcludeResult={overlay?.IsCaptureExclusionVerified ?? false}, position={overlay?.Position}, bounds={overlay?.Bounds}, isVisible={overlay?.IsVisible ?? false}, status={SessionOverlayWindow.LastOverlayDebugStatus ?? "none"}");
#endif
    }

    private static void SetSelected(Button button, bool selected) => SetClass(button, "selected", selected);

    private static void SetClass(Control control, string className, bool active)
    {
        control.Classes.Remove(className);
        if (active)
        {
            control.Classes.Add(className);
        }
    }

    private static IBrush Brush(string key) =>
        Avalonia.Application.Current?.TryFindResource(key, out var resource) == true && resource is IBrush brush
            ? brush
            : Brushes.Black;

    private static string FormatElapsed(TimeSpan elapsed)
    {
        var totalHours = (int)elapsed.TotalHours;
        return $"{totalHours:00}:{elapsed.Minutes:00}:{elapsed.Seconds:00}";
    }
}

/// <summary>Pure view-state helpers for HomeView CTA hierarchy and card presentation.</summary>
public static class HomeViewLogic
{
    public static bool ShouldSubdueHeroStartButton(SessionState state) =>
        state is SessionState.SelectingSource or SessionState.Disclosure or SessionState.ReselectingSource;
}
