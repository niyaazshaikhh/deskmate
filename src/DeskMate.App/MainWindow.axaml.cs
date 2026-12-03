using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Media.Transformation;
using Avalonia.Platform;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskMate.App.Hotkeys;
using DeskMate.App.Motion;
using DeskMate.Application;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Session;
using DeskMate.Application.Updates;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using DeskMate.App.Views;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Installer;
using DeskMate.App.Views.Overlay;
#if DEBUG
using DeskMate.App.Views.Previews;
#endif
using System.Diagnostics;

namespace DeskMate.App;

public partial class MainWindow : Window
{
    private const string PreferencesWarningMessage = "Couldn't save settings. Recent changes may be lost after restart.";
    private readonly AppServices _services;
    private readonly bool _ownsServices;
    private readonly MockUiStateStore _mockState;
    private readonly HomeView _homeView;
    private readonly HistoryView _historyView;
    private readonly AboutView _aboutView;
    private readonly NavigationHistory _navigationHistory = new();
    private readonly SingleModalGate _modalGate = new();
    private readonly DesktopShellActionHandler _shellActions;
    private CancellationTokenSource? _toastCts;
    private CancellationTokenSource? _modalDimCts;
    private CancellationTokenSource? _pageTransitionCts;
    private ResponsiveState _responsiveState;
    private SessionShortcut _lastAppliedHotkey;
    private Window? _activeModalWindow;
    private bool _isShellInitialized;
    private bool _modalDimTargetVisible;
    private bool _exitConfirmed;
    private bool _forceApplicationShutdown;
    private bool _isExitConfirmationInProgress;
    private bool _isWindowClosed;
    private bool _hotkeyReleased;
    private bool _pendingPreferencesWarning;
    private string? _pendingHistoryWarning;

    internal bool IsTrayAvailable { get; set; }
    internal MockUiStateStore SharedStateStore => _mockState;
    public AppServices Services => _services;
    public DesktopShellActionHandler ShellActions => _shellActions;
    public Window? ActiveModalWindow => _activeModalWindow;

    public bool IsModalOpen => _modalGate.IsOpen || _modalDimTargetVisible;

    public MainWindow() : this(AppServices.CreateInMemory(), ownsServices: true)
    {
    }

    public MainWindow(MockUiStateStore sharedState)
        : this(
            AppServices.CreateInMemory(sharedState ?? throw new ArgumentNullException(nameof(sharedState))),
            ownsServices: false)
    {
    }

    public MainWindow(AppServices services) : this(services, ownsServices: false)
    {
    }

    private MainWindow(AppServices services, bool ownsServices)
    {
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _ownsServices = ownsServices;
        _mockState = _services.SharedState;
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        NativeWindowsChrome.Configure(this);
        KeyboardNavigation.SetTabNavigation(Header, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabNavigation(PageContent, KeyboardNavigationMode.Local);
        _navigationHistory.Navigate("Home");
        AddHandler(KeyDownEvent, OnNavigationKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnNavigationPointerPressed, RoutingStrategies.Tunnel);
        Activated += OnMainWindowActivated;
        Deactivated += OnMainWindowDeactivated;
        Opened += OnMainWindowOpened;
        ActualThemeVariantChanged += OnMainWindowThemeChanged;
        PositionChanged += OnMainWindowPositionChanged;
        PropertyChanged += OnMainWindowPropertyChanged;
        ApplyReducedMotionPreference();

#if DEBUG
        AddHandler(KeyDownEvent, OnMockPreviewKeyDown, RoutingStrategies.Tunnel);
        Debug.WriteLine("DeskMate mock previews: Ctrl+Shift+F12 opens Installer; Ctrl+Shift+F11 opens Tray Menu preview.");
#endif

        _homeView = new HomeView();
        _homeView.Initialize(_mockState, this, _services.SessionCoordinator, _services.WindowPickerService,
            _services.ScreenCaptureService, _services.UsesLiveCapture, _services.ProtocolAdapterRegistry,
            _services.AudioPlaybackService, _services.AudioCaptureService);
        _homeView.SetNavigationHandler(tab => NavigateTo(tab));
        _shellActions = new DesktopShellActionHandler(new MainWindowShellHost(this));
        _shellActions.RegisterShutdownCleanup(_services.DisposeScreenCapture);
        _shellActions.RegisterShutdownCleanup(_services.DisposeAudio);
        _shellActions.RegisterShutdownCleanup(_services.DisposeExternalModelPacks);
        _homeView.SessionStateChanged += OnHomeSessionStateChanged;
        _services.LockedWindowLost += OnLockedWindowLost;
        if (Avalonia.Application.Current is App deskMateApp)
        {
            deskMateApp.ShellActions = _shellActions;
        }
        _historyView = new HistoryView();
        _historyView.Initialize(_mockState);
        _aboutView = new AboutView();
        PageContent.Content = _homeView;
        UpdateNavigationAccessibility("Home");

        ConfigureScreenBounds();
        NativeWindowsChrome.PrepareInitialClientSize(this);

        var versionText = AboutView.FormatAssemblyVersion(typeof(MainWindow).Assembly.GetName().Version);
        _aboutView.Initialize(versionText, _services.UpdateCheckService, this);

        UpdateResponsiveState(Width, Height);

        _mockState.SettingsChanged += OnSharedSettingsChanged;
        _mockState.PersistenceError += OnPreferencesWriteFailed;
        _mockState.HistoryPersistenceFailed += OnHistoryPersistenceFailed;
        _pendingHistoryWarning = _mockState.HistoryPersistenceWarning;
        _services.GlobalHotkeyService.HotkeyPressed += OnGlobalHotkeyPressed;
        _services.GlobalHotkeyService.RegistrationFailed += OnGlobalHotkeyRegistrationFailed;
        _shellActions.RegisterShutdownCleanup(ReleaseGlobalHotkey);
        if (_services.GlobalHotkeyService is WindowsGlobalHotkeyService windowsHotkeys)
        {
            windowsHotkeys.AttachWindow(this);
        }

        ApplySettingsToShell(_mockState.Settings);
        _isShellInitialized = true;
    }

    private void OnSharedSettingsChanged(AppSettings settings)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySettingsToShell(settings);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplySettingsToShell(settings));
        }
    }

    private void ApplySettingsToShell(AppSettings settings)
    {
        SyncOverlayAppearance(settings);
        UpdateCloseButtonTooltip(settings.CloseBehavior);
        SyncGlobalHotkey(settings.Shortcut);
    }

    private void SyncGlobalHotkey(SessionShortcut shortcut)
    {
        if (_isWindowClosed || _forceApplicationShutdown || _hotkeyReleased || _lastAppliedHotkey == shortcut)
        {
            return;
        }

        _lastAppliedHotkey = shortcut;
        if (!_services.GlobalHotkeyService.TryRegister(shortcut, out var errorReason) &&
            !string.IsNullOrWhiteSpace(errorReason))
        {
            ShowToast(errorReason);
        }
    }

    private void OnGlobalHotkeyPressed(object? sender, EventArgs e)
    {
        if (_isWindowClosed || _forceApplicationShutdown || _hotkeyReleased)
        {
            return;
        }

        if (Dispatcher.UIThread.CheckAccess())
        {
            HandleGlobalHotkeyPressed();
        }
        else
        {
            Dispatcher.UIThread.Post(HandleGlobalHotkeyPressed);
        }
    }

    private void HandleGlobalHotkeyPressed()
    {
        if (_isWindowClosed || _forceApplicationShutdown || _hotkeyReleased)
        {
            return;
        }

        var sessionState = _homeView.CurrentSessionState;
        if (sessionState is SessionState.Active or SessionState.Connecting)
        {
            _homeView.TriggerSessionShortcut();
            return;
        }

        if (sessionState == SessionState.Stopping)
        {
            return;
        }

        if (TryBringActiveModalToFront())
        {
            return;
        }

        var isBackgroundTrigger = BackgroundShortcutPolicy.IsBackgroundTrigger(
            IsVisible,
            WindowState == WindowState.Minimized,
            IsActive);
        var currentWorkingWindow = _services.WindowPickerService.GetCurrentForegroundWindow();

        if (!isBackgroundTrigger && !ReferenceEquals(PageContent.Content, _homeView))
        {
            NavigateTo("Home");
        }

        _homeView.TriggerSessionShortcut(
            triggeredFromBackground: isBackgroundTrigger,
            currentWorkingWindow: currentWorkingWindow);
    }

    internal void StartSessionFromTray()
    {
        if (_isWindowClosed || _forceApplicationShutdown || _homeView.CurrentSessionState != SessionState.Idle)
        {
            return;
        }

        if (TryBringActiveModalToFront())
        {
            return;
        }

        var isBackgroundTrigger = BackgroundShortcutPolicy.IsBackgroundTrigger(
            IsVisible,
            WindowState == WindowState.Minimized,
            IsActive);
        var currentWorkingWindow = _services.WindowPickerService.GetCurrentForegroundWindow();
        _homeView.TriggerSessionShortcut(
            triggeredFromBackground: isBackgroundTrigger,
            currentWorkingWindow: currentWorkingWindow);
    }

    private bool TryBringActiveModalToFront()
    {
        if (!IsModalOpen && _activeModalWindow is null)
        {
            return false;
        }

        if (_activeModalWindow is { IsVisible: true } activeModal)
        {
            if (activeModal.WindowState == WindowState.Minimized)
            {
                activeModal.WindowState = WindowState.Normal;
            }

            activeModal.Activate();
        }

        return true;
    }

    private void OnGlobalHotkeyRegistrationFailed(object? sender, string errorReason)
    {
        if (_isWindowClosed || _forceApplicationShutdown || string.IsNullOrWhiteSpace(errorReason))
        {
            return;
        }

        ShowToast(errorReason);
    }

    private void ReleaseGlobalHotkey()
    {
        if (_hotkeyReleased)
        {
            return;
        }

        _hotkeyReleased = true;
        _services.GlobalHotkeyService.HotkeyPressed -= OnGlobalHotkeyPressed;
        _services.GlobalHotkeyService.RegistrationFailed -= OnGlobalHotkeyRegistrationFailed;
        _services.GlobalHotkeyService.Unregister();
    }

    private void UpdateCloseButtonTooltip(CloseBehavior behavior)
    {
        if (CloseCaptionButton is null)
        {
            return;
        }

        if (behavior == CloseBehavior.CloseApplication)
        {
            ToolTip.SetTip(CloseCaptionButton, "Close DeskMate");
            AutomationProperties.SetName(CloseCaptionButton, "Close DeskMate");
        }
        else
        {
            ToolTip.SetTip(CloseCaptionButton, "Hide to tray");
            AutomationProperties.SetName(CloseCaptionButton, "Hide DeskMate to system tray");
        }
    }

    private static void SyncOverlayAppearance(AppSettings settings) =>
        Views.Overlay.SessionOverlayWindow.SetSessionAppearance(
            settings.SessionIconOpacity.Value,
            settings.SessionIconSize.Value,
            settings.SessionIconColor);

    private void OnMainWindowActivated(object? sender, EventArgs e)
    {
        Classes.Set("window-inactive", false);
        ApplyReducedMotionPreference();
        UpdateShellForegroundState();
    }

    private void OnMainWindowDeactivated(object? sender, EventArgs e) =>
        Classes.Set("window-inactive", true);

    private void OnMainWindowOpened(object? sender, EventArgs e)
    {
        NativeWindowsChrome.ApplyDwmAttributes(this);
        EnsureWithinCurrentWorkArea();
        Classes.Set("window-inactive", !IsActive);
        PersistMainWindowPlacementIfNormal();
        UpdateShellForegroundState();
    }

    private void OnMainWindowThemeChanged(object? sender, EventArgs e) =>
        NativeWindowsChrome.ApplyDwmAttributes(this);

    private void OnMainWindowPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == WindowStateProperty)
        {
            UpdateShellForegroundState();
        }
        else if (e.Property == IsVisibleProperty)
        {
            TryShowPersistenceWarnings();
        }
    }

    private void UpdateShellForegroundState()
    {
        var foregroundActive = !_isWindowClosed && IsVisible && WindowState != WindowState.Minimized;
        _homeView.SetShellForegroundActive(foregroundActive);
        if (PageContent.Content is CaptureView activeCapture)
        {
            activeCapture.SetShellForegroundActive(foregroundActive);
        }

        TryShowPersistenceWarnings();
    }

    private void OnMainWindowPositionChanged(object? sender, PixelPointEventArgs e) =>
        PersistMainWindowPlacementIfNormal();

    private void PersistMainWindowPlacementIfNormal()
    {
        if (!_isShellInitialized || _isWindowClosed || _forceApplicationShutdown || !IsVisible)
        {
            return;
        }

        var screen = Screens.ScreenFromWindow(this) ?? Screens.ScreenFromPoint(Position);
        if (screen is null)
        {
            return;
        }

        var logicalWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        var logicalHeight = Bounds.Height > 0 ? Bounds.Height : Height;
        var workArea = screen.WorkingArea;
        if (!WindowSizing.ShouldPersistPlacement(
                Position.X,
                Position.Y,
                logicalWidth,
                logicalHeight,
                WindowState,
                IsVisible,
                workArea.X,
                workArea.Y,
                workArea.Width,
                workArea.Height,
                screen.Scaling))
        {
            return;
        }

        _mockState.SetMainWindowPlacement(Position.X, Position.Y, logicalWidth, logicalHeight);
    }

    private void EnsureWithinCurrentWorkArea()
    {
        var screen = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        if (screen is null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
        {
            return;
        }

        var scale = screen.Scaling > 0 ? screen.Scaling : 1d;
        var workArea = screen.WorkingArea;
        var logicalWidth = Bounds.Width > 0 ? Bounds.Width : Width;
        var logicalHeight = Bounds.Height > 0 ? Bounds.Height : Height;
        var clamped = WindowSizing.ClampPositionToWorkArea(
            Position.X,
            Position.Y,
            logicalWidth,
            logicalHeight,
            workArea.X,
            workArea.Y,
            workArea.Width,
            workArea.Height,
            scale);

        if (clamped != Position)
        {
            Position = clamped;
        }
    }

    private void ConfigureScreenBounds()
    {
        var savedPlacement = _mockState.MainWindowPlacement;
        var screen = savedPlacement is { } saved
            ? Screens.ScreenFromPoint(new PixelPoint(saved.X, saved.Y))
              ?? Screens.ScreenFromBounds(new PixelRect(
                  saved.X,
                  saved.Y,
                  Math.Max(1, (int)Math.Round(saved.Width)),
                  Math.Max(1, (int)Math.Round(saved.Height))))
              ?? Screens.Primary
            : Screens.Primary;

        if (screen is null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var scale = screen.Scaling > 0 ? screen.Scaling : 1d;
        var workArea = screen.WorkingArea;
        WindowLaunchBounds bounds;
        try
        {
            bounds = savedPlacement is { } placement
                ? WindowSizing.RestorePlacement(
                    placement,
                    workArea.X,
                    workArea.Y,
                    workArea.Width,
                    workArea.Height,
                    scale,
                    MinWidth,
                    MinHeight)
                : WindowSizing.CalculateInitialBounds(
                    workArea.X,
                    workArea.Y,
                    workArea.Width,
                    workArea.Height,
                    scale,
                    MinWidth,
                    MinHeight);
        }
        catch (ArgumentOutOfRangeException)
        {
            // A work area below the supported minimum cannot contain the shell without clipping.
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        // Allow smooth unrestricted resizing within the usable display work area while opening centered or restored.
        MaxWidth = Math.Max(MinWidth, workArea.Width / scale);
        MaxHeight = Math.Max(MinHeight, workArea.Height / scale);
        Width = bounds.Width;
        Height = bounds.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(bounds.PositionX, bounds.PositionY);
    }

    private void OnNavigationTabClick(object? sender, RoutedEventArgs e)
    {
        if (IsModalOpen || sender is not Button selectedTab || selectedTab.Tag is not string tabName)
        {
            return;
        }

        foreach (var tab in NavigationTabs.Children.OfType<Button>())
        {
            tab.Classes.Remove("active");
        }

        selectedTab.Classes.Add("active");
        NavigateTo(tabName);
    }

#if DEBUG
    private async void OnMockPreviewKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers != (KeyModifiers.Control | KeyModifiers.Shift))
        {
            return;
        }

        if (e.Key == Key.F12)
        {
            e.Handled = true;
            var result = await ShowModalDialogAsync<InstallerWizardResult?>(
                owner => new InstallerWindow(owner._mockState.Providers),
                suppressedResult: null,
                returnFocusTo: HomeTab);
            if (result == InstallerWizardResult.Finished)
            {
                NavigateTo("Home");
            }
        }
        else if (e.Key == Key.F11)
        {
            e.Handled = true;
            new TrayMenuPreviewWindow().Show(this);
        }
    }
#endif

    private void NavigateTo(string tabName, bool recordHistory = true)
    {
        if (recordHistory)
        {
            _navigationHistory.Navigate(tabName);
        }

        foreach (var tab in NavigationTabs.Children.OfType<Button>())
        {
            tab.Classes.Remove("active");
            if (tab.Tag is string candidate && StringComparer.Ordinal.Equals(candidate, tabName))
            {
                tab.Classes.Add("active");
            }
        }

        UpdateNavigationAccessibility(tabName);

        CancelPendingPageTransition();
        if (PageContent.Content is Visual previousVisual)
        {
            WindowMotion.ResetIdentity(previousVisual);
        }

        if (PageContent.Content is SettingsView currentSettingsView &&
            !StringComparer.Ordinal.Equals(tabName, "Settings"))
        {
            currentSettingsView.CloseTemporaryOpacityPreview();
        }

        Classes.Set("history-page", StringComparer.Ordinal.Equals(tabName, "History"));

        var nextView = tabName switch
        {
            "Home" => _homeView,
            "Model" => CreateModelView(),
            "Capture" => CreateCaptureView(),
            "History" => _historyView,
            "Settings" => CreateSettingsView(),
            "About" => _aboutView,
            _ => CreatePlaceholder(tabName)
        };
        ApplyResponsiveClasses(nextView, _responsiveState);
        PageContent.Content = nextView;
        UpdateShellForegroundState();
        AnimateIncomingPage(nextView);
    }

    private void CancelPendingPageTransition()
    {
        if (_pageTransitionCts is { } cts)
        {
            _pageTransitionCts = null;
            cts.Cancel();
            cts.Dispose();
        }
    }

    private async void AnimateIncomingPage(Control page)
    {
        CancelPendingPageTransition();

        var suppress = Classes.Contains(MotionPolicy.ReducedMotionClass) || MotionPolicy.ShouldSuppressTransitions();
        if (suppress)
        {
            WindowMotion.ResetIdentity(page);
            return;
        }

        var cts = new CancellationTokenSource();
        _pageTransitionCts = cts;
        try
        {
            await WindowMotion.AnimateEnterAsync(
                page,
                MotionTokens.SectionSwitch,
                MotionTokens.SectionEnterFromTransform,
                fromOpacity: 0d,
                reducedMotionOverride: false);
        }
        finally
        {
            page.Transitions = null;
            page.Opacity = 1d;
            page.RenderTransform = null;
            page.RenderTransformOrigin = RelativePoint.Center;

            if (ReferenceEquals(_pageTransitionCts, cts))
            {
                _pageTransitionCts = null;
            }

            cts.Dispose();
        }
    }

    private static readonly string[] OrderedNavigationTabs = ["Home", "Model", "Capture", "History", "Settings", "About"];

    private void OnNavigationKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled)
        {
            return;
        }

        var modifiers = e.KeyModifiers;
        if (e.Key == Key.Escape && modifiers == KeyModifiers.None)
        {
            if (TryHandleLayeredEscape())
            {
                e.Handled = true;
            }

            return;
        }

        var isRecording = IsShortcutRecordingActive() || IsShortcutRecordingFocused();
        if (WindowShortcutRouter.ShouldSuppressWindowShortcuts(IsModalOpen, isRecording, IsTextEntryFocused()))
        {
            return;
        }

        if (modifiers == (KeyModifiers.Control | KeyModifiers.Alt) &&
            ShortcutRecordingLogic.TryGetShortcutCharacter(e.Key, out var shortcutKey) &&
            shortcutKey == _mockState.Settings.Shortcut.Key)
        {
            e.Handled = true;
            if (_services.GlobalHotkeyService.RegisteredShortcut == _mockState.Settings.Shortcut)
            {
                return;
            }

            if (!ReferenceEquals(PageContent.Content, _homeView))
            {
                NavigateTo("Home");
            }

            _homeView.TriggerSessionShortcut();
            return;
        }

        if ((e.Key == Key.Left && modifiers == KeyModifiers.Alt) ||
            (e.Key == Key.BrowserBack && modifiers == KeyModifiers.None))
        {
            e.Handled = NavigateHistory(back: true);
            return;
        }

        if ((e.Key == Key.Right && modifiers == KeyModifiers.Alt) ||
            (e.Key == Key.BrowserForward && modifiers == KeyModifiers.None))
        {
            e.Handled = NavigateHistory(back: false);
            return;
        }

        if (e.Key == Key.Tab && modifiers is KeyModifiers.Control or (KeyModifiers.Control | KeyModifiers.Shift))
        {
            CyclePrimaryTab(reverse: (modifiers & KeyModifiers.Shift) != 0);
            e.Handled = true;
            return;
        }

        if (WindowShortcutRouter.TryResolveNavigationTab(e.Key, modifiers, out var tab))
        {
            if (!StringComparer.Ordinal.Equals(_navigationHistory.Current, tab))
            {
                NavigateTo(tab);
            }

            e.Handled = true;
        }
    }

    private bool TryHandleLayeredEscape()
    {
        var isRecording = IsShortcutRecordingActive() || IsShortcutRecordingFocused();
        var openComboBox = FindOpenComboBox();
        var hasHistoryInspector = PageContent.Content is HistoryView && _mockState.SelectedHistorySessionId is not null;
        var layer = LayeredEscapePolicy.ResolveLayer(
            hasOpenModal: IsModalOpen,
            isShortcutRecording: isRecording,
            hasOpenComboBox: openComboBox is not null,
            hasOpenHistoryInspector: hasHistoryInspector);

        switch (layer)
        {
            case EscapeLayerAction.CancelShortcutRecording when PageContent.Content is SettingsView settingsView:
                return settingsView.CancelShortcutRecording();
            case EscapeLayerAction.CloseComboBox when openComboBox is not null:
                openComboBox.IsDropDownOpen = false;
                openComboBox.Focus();
                return true;
            case EscapeLayerAction.CloseHistoryInspector when PageContent.Content is HistoryView historyView:
                return historyView.CloseOpenInspector();
            default:
                return false;
        }
    }

    private ComboBox? FindOpenComboBox() =>
        this.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(combo => combo.IsDropDownOpen);

    private void OnNavigationPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (IsModalOpen || IsShortcutRecordingActive() || IsShortcutRecordingFocused())
        {
            return;
        }

        var kind = e.GetCurrentPoint(this).Properties.PointerUpdateKind;
        if (kind == PointerUpdateKind.XButton1Pressed)
        {
            e.Handled = NavigateHistory(back: true);
        }
        else if (kind == PointerUpdateKind.XButton2Pressed)
        {
            e.Handled = NavigateHistory(back: false);
        }
    }

    private bool NavigateHistory(bool back)
    {
        var destination = back ? _navigationHistory.GoBack() : _navigationHistory.GoForward();
        if (destination is null)
        {
            return false;
        }

        NavigateTo(destination, recordHistory: false);
        return true;
    }

    private void CyclePrimaryTab(bool reverse)
    {
        var index = Array.IndexOf(OrderedNavigationTabs, _navigationHistory.Current ?? "Home");
        var next = (index + (reverse ? OrderedNavigationTabs.Length - 1 : 1)) % OrderedNavigationTabs.Length;
        NavigateTo(OrderedNavigationTabs[next]);
    }

    private bool IsTextEntryFocused() => FocusedControl() is TextBox;

    private bool IsShortcutRecordingFocused() => FocusedControl() is TextBox textBox &&
        AutomationProperties.GetName(textBox)?.Contains("Shortcut recording field", StringComparison.OrdinalIgnoreCase) == true;

    private bool IsShortcutRecordingActive() => PageContent.Content is SettingsView settingsView &&
        settingsView.FindControl<StackPanel>("ShortcutRecordingPanel")?.IsVisible == true;

    private Control? FocusedControl() => TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement() as Control;

    public void NavigateToSettingsShortcut()
    {
        NavigateTo("Settings");
        Dispatcher.UIThread.Post(() =>
        {
            if (PageContent.Content is SettingsView settingsView)
            {
                settingsView.FocusKeyboardShortcutEdit();
            }
        });
    }

    private void UpdateNavigationAccessibility(string selectedTabName)
    {
        foreach (var tab in NavigationTabs.Children.OfType<Button>())
        {
            if (tab.Tag is string tabName)
            {
                AutomationProperties.SetName(tab, StringComparer.Ordinal.Equals(tabName, selectedTabName)
                    ? $"{tabName}, selected page"
                    : tabName);
            }
        }
    }

    private Control CreateModelView()
    {
        var view = new ModelView();
        view.Initialize(_mockState, _services.ModelCatalogService, this);
        return view;
    }

    private Control CreateCaptureView()
    {
        var view = new CaptureView();
        view.Initialize(_mockState, this, _services.ScreenCaptureService, _services.UsesLiveCapture,
            () => _homeView.StreamingProviderName, () => _homeView.LiveMicrophoneEnabled);
        view.ApplyReducedMotion(Classes.Contains(MotionPolicy.ReducedMotionClass));
        view.SetShellForegroundActive(!_isWindowClosed && IsVisible && WindowState != WindowState.Minimized);
        return view;
    }

    private void ApplyReducedMotionPreference()
    {
        var suppressTransitions = MotionPolicy.ApplyTo(this);
        if (PageContent.Content is SettingsView activeSettings)
        {
            activeSettings.ApplyReducedMotion(suppressTransitions);
        }
        else if (PageContent.Content is CaptureView activeCapture)
        {
            activeCapture.ApplyReducedMotion(suppressTransitions);
        }

        SessionOverlayWindow.SyncReducedMotionOnOpenOverlays();
    }

    private Control CreateSettingsView()
    {
        var view = new SettingsView();
        view.Initialize(_mockState, this, _services.GlobalHotkeyService);
        view.ApplyReducedMotion(Classes.Contains(MotionPolicy.ReducedMotionClass));
        return view;
    }

    private static Control CreatePlaceholder(string tabName)
    {
        var heading = new TextBlock
        {
            Text = tabName,
            FontSize = 29,
            FontWeight = FontWeight.SemiBold
        };
        var message = new TextBlock
        {
            Text = tabName == "History" ? "No sessions yet" : $"The {tabName} screen is a mock placeholder.",
            FontSize = 16,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "shell-secondary-copy" }
        };

        return new StackPanel
        {
            Spacing = 12,
            Children = { heading, message }
        };
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e)
    {
        if (_isWindowClosed || WindowState == WindowState.Minimized)
        {
            return;
        }

        // Delegate minimize transition directly to native Windows DWM chrome.
        WindowState = WindowState.Minimized;
    }

    private void OnHomeSessionStateChanged(object? sender, EventArgs e) =>
        _shellActions.NotifySessionStateChanged();

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        var hasRestoreSurface = _shellActions.HasLiveSystemTray;
        var disposition = ExitGuardPolicy.ResolveCloseDisposition(
            _mockState.Settings.CloseBehavior,
            _homeView.CurrentSessionState,
            isForceShutdown: _exitConfirmed || _forceApplicationShutdown,
            isApplicationOrOsShutdown: isAppOrOsShutdown,
            hasRestoreSurface: hasRestoreSurface);

        switch (disposition)
        {
            case MainWindowCloseDisposition.PromptConfirmSessionExit:
                e.Cancel = true;
                if (!_isExitConfirmationInProgress && !IsModalOpen)
                {
                    PromptConfirmExitOnActiveSession();
                }

                return;

            case MainWindowCloseDisposition.HideToBackground:
                e.Cancel = true;
                Hide();
                UpdateShellForegroundState();
                return;
        }

        if (PageContent.Content is SettingsView currentSettingsView)
        {
            currentSettingsView.CloseTemporaryOpacityPreview();
        }

        base.OnClosing(e);
        if (!e.Cancel)
        {
            PersistMainWindowPlacementIfNormal();
            CancelPendingModalDim();
            CancelPendingToast();
            _homeView.ForceEndSessionOnExit();
            _shellActions.RunRegisteredCleanupHooksOnce();
            _mockState.FlushPreferences();
            _mockState.SettingsChanged -= OnSharedSettingsChanged;
            Views.Overlay.SessionOverlayWindow.CloseAllOpenOverlays();
        }
    }

    private void OnLockedWindowLost(object? sender, EventArgs e) => _homeView.RefreshAfterLockedWindowLoss();

    internal bool SuppressFloatingOverlay =>
        _services.UsesLiveCapture && !_services.SessionCoordinator.IsDebugPreview &&
        (_homeView.CurrentSessionState == DeskMate.Domain.Session.SessionState.Connecting ||
         ((_homeView.CurrentSessionState == DeskMate.Domain.Session.SessionState.Active ||
           _services.ScreenCaptureService.IsCapturing) &&
          !DeskMate.Application.Capture.OverlayCaptureExclusionPolicy.ShouldAllowLiveCapturePlatform(
              System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
              isDebugPreview: false,
              allowUnverifiedArm64DebugOverride: DeskMate.Application.Capture.OverlayCaptureExclusionPolicy.IsDebugArm64OverrideEnabled())));

    protected override void OnClosed(EventArgs e)
    {
        _isWindowClosed = true;
        UpdateShellForegroundState();
        CancelPendingModalDim();
        CancelPendingToast();
        CancelPendingPageTransition();
        if (_activeModalWindow is { Owner: null } standaloneModal)
        {
            _activeModalWindow = null;
            try
            {
                standaloneModal.Close();
            }
            catch
            {
                // Ignore standalone modal already closing or torn down.
            }
        }

        Activated -= OnMainWindowActivated;
        Deactivated -= OnMainWindowDeactivated;
        Opened -= OnMainWindowOpened;
        ActualThemeVariantChanged -= OnMainWindowThemeChanged;
        PositionChanged -= OnMainWindowPositionChanged;
        PropertyChanged -= OnMainWindowPropertyChanged;
        RemoveHandler(KeyDownEvent, OnNavigationKeyDown);
        RemoveHandler(PointerPressedEvent, OnNavigationPointerPressed);
#if DEBUG
        RemoveHandler(KeyDownEvent, OnMockPreviewKeyDown);
#endif
        ReleaseGlobalHotkey();
        _mockState.SettingsChanged -= OnSharedSettingsChanged;
        _mockState.PersistenceError -= OnPreferencesWriteFailed;
        _mockState.HistoryPersistenceFailed -= OnHistoryPersistenceFailed;
        _homeView.SessionStateChanged -= OnHomeSessionStateChanged;
        _services.LockedWindowLost -= OnLockedWindowLost;
        _services.CaptureScopeGuard.ReleaseLock();
        _homeView.DisposeOnShellClosed();
        _historyView.DisposeView();

        if (PageContent.Content is Visual currentVisual)
        {
            WindowMotion.ResetIdentity(currentVisual);
        }

        PageContent.Content = null;
        DataContext = null;

        if (_ownsServices)
        {
            _services.Dispose();
        }

        if (Avalonia.Application.Current is App deskMateApp &&
            ReferenceEquals(deskMateApp.ShellActions, _shellActions))
        {
            deskMateApp.ShellActions = null;
        }

        base.OnClosed(e);
    }

    private void RestoreAndActivateMainWindow()
    {
        if (_isWindowClosed)
        {
            return;
        }

        var wasHidden = !IsVisible;
        var wasMinimized = WindowState == WindowState.Minimized;

        if (wasHidden)
        {
            Show();
        }

        if (wasMinimized)
        {
            WindowState = WindowState.Normal;
        }

        UpdateShellForegroundState();
        EnsureWithinCurrentWorkArea();
        Activate();

        var activeOwnedDialog = OwnedWindows.LastOrDefault(owned => owned.IsVisible);
        activeOwnedDialog?.Activate();
    }

    private void EnsureVisibleWhenTrayUnavailable()
    {
        if (!_isWindowClosed && !IsVisible)
        {
            RestoreAndActivateMainWindow();
        }
    }

    private sealed class MainWindowShellHost(MainWindow owner) : IDesktopShellHost
    {
        public DeskMate.Domain.Session.SessionState CurrentSessionState => owner._homeView.CurrentSessionState;

        public bool HasLiveSystemTray => owner.IsTrayAvailable;

        public void ShowRestoreAndActivateMainWindow() => owner.RestoreAndActivateMainWindow();

        public void EnsureMainWindowVisibleIfNoTray() => owner.EnsureVisibleWhenTrayUnavailable();

        public bool StopActiveOrConnectingSession() => owner._homeView.StopSessionFromShell();

        public void FinalizeSessionForShutdown()
        {
            owner.PersistMainWindowPlacementIfNormal();
            if (owner.PageContent.Content is SettingsView currentSettingsView)
            {
                currentSettingsView.CloseTemporaryOpacityPreview();
            }

            owner._homeView.ForceEndSessionOnExit();
            owner._mockState.FlushPreferences();
        }

        public void ConfirmCloseOrShutdown()
        {
            owner.RestoreAndActivateMainWindow();
            owner.PromptConfirmExitOnActiveSession();
        }

        public void CloseAllWindowsAndShutdown()
        {
            owner._forceApplicationShutdown = true;
            owner._exitConfirmed = true;
            Views.Overlay.SessionOverlayWindow.CloseAllOpenOverlays();

            if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
            {
                foreach (var window in desktop.Windows.ToArray())
                {
                    if (!ReferenceEquals(window, owner))
                    {
                        try
                        {
                            window.Close();
                        }
                        catch
                        {
                            // Ignore windows already closing or torn down.
                        }
                    }
                }

                if (!owner._isWindowClosed)
                {
                    try
                    {
                        owner.Close();
                    }
                    catch
                    {
                        // Ignore if MainWindow is already closing or closed.
                    }
                }

                desktop.Shutdown(0);
            }
            else if (!owner._isWindowClosed)
            {
                owner.Close();
            }
        }
    }

    private async void PromptConfirmExitOnActiveSession()
    {
        if (_isExitConfirmationInProgress)
        {
            return;
        }

        _isExitConfirmationInProgress = true;
        try
        {
            var confirmed = await ShowModalBoolDialogAsync(_ => new ConfirmCloseSessionDialog(), CloseCaptionButton);
            if (confirmed)
            {
                _shellActions.CloseApplicationCompletely();
            }
        }
        finally
        {
            _isExitConfirmationInProgress = false;
        }
    }

    public Task<bool> ShowModalBoolDialogAsync(Func<MainWindow, Window> dialogFactory, Control? returnFocusTo = null) =>
        ShowModalDialogAsync<bool>(dialogFactory, suppressedResult: false, returnFocusTo);

    public Task<TResult> ShowModalDialogAsync<TResult>(
        Func<MainWindow, Window> dialogFactory,
        TResult suppressedResult,
        Control? returnFocusTo = null) =>
        RunModalCoreAsync(
            owner =>
            {
                var dialog = dialogFactory(owner);
                owner._activeModalWindow = dialog;
                return dialog.ShowDialog<TResult>(owner);
            },
            suppressedResult,
            returnFocusTo,
            useMainWindowChrome: true);

    public Task<TDialog?> ShowModalWindowAsync<TDialog>(Func<MainWindow, TDialog> dialogFactory, Control? returnFocusTo = null)
        where TDialog : Window =>
        RunModalCoreAsync(
            async owner =>
            {
                var dialog = dialogFactory(owner);
                owner._activeModalWindow = dialog;
                await dialog.ShowDialog(owner);
                return dialog;
            },
            suppressedResult: (TDialog?)null,
            returnFocusTo,
            useMainWindowChrome: true);

    /// <summary>
    /// Runs an unowned standalone dialog under the shared <see cref="SingleModalGate"/> without
    /// activating <see cref="MainWindow"/> or showing its modal backdrop dimmer.
    /// </summary>
    public Task<TResult> ShowStandaloneModalDialogAsync<TResult>(
        Func<Window> dialogFactory,
        Func<Window, Window?, Task<TResult>> showStandaloneAsync,
        TResult suppressedResult) =>
        RunModalCoreAsync(
            owner =>
            {
                var dialog = dialogFactory();
                owner._activeModalWindow = dialog;
                return showStandaloneAsync(dialog, owner);
            },
            suppressedResult,
            returnFocusTo: null,
            useMainWindowChrome: false);

    private async Task<TResult> RunModalCoreAsync<TResult>(
        Func<MainWindow, Task<TResult>> showAsync,
        TResult suppressedResult,
        Control? returnFocusTo,
        bool useMainWindowChrome)
    {
        if (IsModalOpen || !_modalGate.TryEnter())
        {
            return suppressedResult;
        }

        var fallbackFocus = useMainWindowChrome ? (returnFocusTo ?? FocusedControl()) : null;
        if (useMainWindowChrome)
        {
            SetModalDimOverlayVisible(true);
        }

        try
        {
            return await showAsync(this);
        }
        finally
        {
            _activeModalWindow = null;
            if (useMainWindowChrome)
            {
                SetModalDimOverlayVisible(false);
            }

            _modalGate.Exit();
            TryShowPersistenceWarnings();
            if (useMainWindowChrome)
            {
                RestoreFocusAfterModal(fallbackFocus);
            }
        }
    }

    private void RestoreFocusAfterModal(Control? preferredControl)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (IsModalOpen)
            {
                return;
            }

            if (preferredControl is not null &&
                TopLevel.GetTopLevel(preferredControl) == this &&
                preferredControl.IsEffectivelyVisible &&
                preferredControl.IsEffectivelyEnabled &&
                preferredControl.Focusable)
            {
                preferredControl.Focus();
                return;
            }

            var activeTab = NavigationTabs.Children
                .OfType<Button>()
                .FirstOrDefault(tab => tab.Classes.Contains("active"));
            activeTab?.Focus();
        }, DispatcherPriority.Input);
    }

    private void OnPreferencesWriteFailed() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isWindowClosed && !_forceApplicationShutdown)
            {
                _pendingPreferencesWarning = true;
                TryShowPersistenceWarnings();
            }
        });

    private void TryShowPersistenceWarnings()
    {
        if (!_isShellInitialized || _isWindowClosed || !IsVisible || WindowState == WindowState.Minimized || IsModalOpen)
        {
            return;
        }

        var message = _pendingHistoryWarning;
        if (_pendingPreferencesWarning)
        {
            message = message is null ? PreferencesWarningMessage : $"{PreferencesWarningMessage}\n{message}";
        }

        if (message is not null)
        {
            _pendingPreferencesWarning = false;
            _pendingHistoryWarning = null;
            ShowToast(message, isWarning: true);
        }
    }

    private void OnHistoryPersistenceFailed(string message) =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!_isWindowClosed && !_forceApplicationShutdown)
            {
                _pendingHistoryWarning = message;
                TryShowPersistenceWarnings();
            }
        });

    public void ShowToast(string message, bool isWarning = false)
    {
        if (string.IsNullOrWhiteSpace(message))
        {
            return;
        }

        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => ShowToast(message, isWarning));
            return;
        }

        ShowToastCoreAsync(message.Trim(), isWarning);
    }

    private async void ShowToastCoreAsync(string message, bool isWarning)
    {
        CancelPendingToast();
        var cts = new CancellationTokenSource();
        _toastCts = cts;
        var suppressMotion = Classes.Contains(MotionPolicy.ReducedMotionClass) || MotionPolicy.ShouldSuppressTransitions();

        ToastTextBlock.Text = message;
        ToastOverlay.Classes.Set("warning", isWarning);
        ToastOverlay.RenderTransform = suppressMotion
            ? null
            : TransformOperations.Parse("translateY(6px)");
        ToastOverlay.Opacity = suppressMotion ? 1d : 0d;
        ToastOverlay.IsVisible = true;
        if (suppressMotion)
        {
            ToastOverlay.Opacity = 1d;
            ToastOverlay.RenderTransform = null;
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (!cts.IsCancellationRequested && ToastOverlay.IsVisible)
                {
                    ToastOverlay.Opacity = 1d;
                    ToastOverlay.RenderTransform = TransformOperations.Identity;
                }
            }, DispatcherPriority.Render);
        }

        try
        {
            await Task.Delay(2400, cts.Token);
            ToastOverlay.Opacity = 0;
            if (!suppressMotion)
            {
                ToastOverlay.RenderTransform = TransformOperations.Parse("translateY(6px)");
                await Task.Delay(MotionTokens.ToastFade, cts.Token);
            }

            if (!cts.IsCancellationRequested)
            {
                ToastOverlay.IsVisible = false;
                ToastOverlay.RenderTransform = suppressMotion ? null : TransformOperations.Parse("translateY(6px)");
            }
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer toast or window teardown.
        }
    }

    private void CancelPendingToast()
    {
        if (_toastCts is null)
        {
            return;
        }

        _toastCts.Cancel();
        _toastCts.Dispose();
        _toastCts = null;
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    public void SetModalDimOverlayVisible(bool visible)
    {
        _modalDimTargetVisible = visible;
        CancelPendingModalDim();

        var suppress = Classes.Contains(MotionPolicy.ReducedMotionClass) || MotionPolicy.ShouldSuppressTransitions();
        if (suppress)
        {
            ModalDimOverlay.Transitions = null;
            ModalDimOverlay.Opacity = visible ? 1d : 0d;
            ModalDimOverlay.IsVisible = visible;
            return;
        }

        if (visible)
        {
            ModalDimOverlay.Transitions = null;
            if (!ModalDimOverlay.IsVisible)
            {
                ModalDimOverlay.Opacity = 0d;
                ModalDimOverlay.IsVisible = true;
            }

            ModalDimOverlay.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = Visual.OpacityProperty,
                    Duration = MotionTokens.DimEnter,
                    Easing = MotionTokens.EnterEasing
                }
            };
            Dispatcher.UIThread.Post(() =>
            {
                if (_modalDimTargetVisible && !_isWindowClosed)
                {
                    ModalDimOverlay.Opacity = 1d;
                }
            }, DispatcherPriority.Render);
            return;
        }

        if (!ModalDimOverlay.IsVisible)
        {
            ModalDimOverlay.Transitions = null;
            ModalDimOverlay.Opacity = 0d;
            return;
        }

        _ = FadeOutModalDimAsync();
    }

    private async Task FadeOutModalDimAsync()
    {
        var cts = new CancellationTokenSource();
        _modalDimCts = cts;
        ModalDimOverlay.Transitions = new Transitions
        {
            new DoubleTransition
            {
                Property = Visual.OpacityProperty,
                Duration = MotionTokens.ExitFast,
                Easing = MotionTokens.ExitEasing
            }
        };
        ModalDimOverlay.Opacity = 0d;

        try
        {
            await Task.Delay(MotionTokens.ExitFast, cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_modalDimCts, cts))
            {
                _modalDimCts = null;
            }

            cts.Dispose();
        }

        if (!_modalDimTargetVisible && !_isWindowClosed)
        {
            ModalDimOverlay.Transitions = null;
            ModalDimOverlay.IsVisible = false;
        }
    }

    private void CancelPendingModalDim()
    {
        if (_modalDimCts is null)
        {
            return;
        }

        _modalDimCts.Cancel();
        _modalDimCts.Dispose();
        _modalDimCts = null;
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Never mutate Width/Height here: fighting native OS DWM resize causes jagged stutter.
        UpdateResponsiveState(e.NewSize.Width, e.NewSize.Height);
        PersistMainWindowPlacementIfNormal();
    }

    private void UpdateResponsiveState(double width, double height)
    {
        var next = ResponsiveBreakpoints.Classify(width, height);
        if (next == _responsiveState)
        {
            return;
        }

        _responsiveState = next;
        Classes.Set("compact", next.IsCompact);
        Classes.Set("compact-width", next.IsCompactWidth);
        Classes.Set("wide", next.IsWide);
        ApplyResponsiveClasses(PageContent.Content as Control, next);
    }

    private static void ApplyResponsiveClasses(Control? view, ResponsiveState state)
    {
        if (view is null)
        {
            return;
        }

        view.Classes.Set("compact", state.IsCompact);
        view.Classes.Set("compact-width", state.IsCompactWidth);
        view.Classes.Set("wide", state.IsWide);

        if (view is HistoryView historyView)
        {
            historyView.RefreshResponsiveLayout();
        }
    }
}

public readonly record struct ResponsiveState(
    bool IsCompact,
    bool IsCompactWidth,
    bool IsWide);

/// <summary>
/// Threshold classifier for shell and page-level responsive layout transitions.
/// </summary>
public static class ResponsiveBreakpoints
{
    public const double CompactMaxWidthExclusive = 880d;
    public const double CompactMaxHeightExclusive = 500d;
    public const double WideMinWidthInclusive = 1180d;
    public const double ContentMaxWidth = 1160d;

    public static ResponsiveState Classify(double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height))
        {
            return default;
        }

        return new ResponsiveState(
            IsCompact: width < CompactMaxWidthExclusive || height < CompactMaxHeightExclusive,
            IsCompactWidth: width < CompactMaxWidthExclusive,
            IsWide: width >= WideMinWidthInclusive);
    }
}

public static class DeskMateWindowIcon
{
    private static readonly Lazy<WindowIcon?> SharedIcon = new(LoadWindowIcon, LazyThreadSafetyMode.ExecutionAndPublication);

    internal static WindowIcon? GetSharedIcon() => SharedIcon.Value;

    public static void Apply(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (SharedIcon.Value is { } icon)
        {
            window.Icon = icon;
        }
    }

    private static WindowIcon? LoadWindowIcon()
    {
        try
        {
            using var stream = AssetLoader.Open(new Uri("avares://DeskMate.App/Assets/Brand/DeskMateTaskbarIcon256.png"));
            return new WindowIcon(new Bitmap(stream));
        }
        catch
        {
            return null;
        }
    }
}

public readonly record struct WindowLaunchBounds(
    double Width,
    double Height,
    double MaxWidth,
    double MaxHeight,
    int PositionX,
    int PositionY);

public readonly record struct WindowResizeBounds(double Width, double Height);

/// <summary>Pure helpers for work-area-aware 16:9 launch and resize calculations.</summary>
public static class WindowSizing
{
    public const double AspectRatio = 16d / 9d;
    public const double DefaultOccupancy = 0.75d;

    public static WindowLaunchBounds CalculateInitialBounds(
        double workAreaX,
        double workAreaY,
        double workAreaWidthPixels,
        double workAreaHeightPixels,
        double scalingFactor,
        double minWidth,
        double minHeight,
        double occupancy = DefaultOccupancy)
    {
        if (!double.IsFinite(workAreaX) || !double.IsFinite(workAreaY) ||
            !double.IsFinite(workAreaWidthPixels) || !double.IsFinite(workAreaHeightPixels) ||
            !double.IsFinite(scalingFactor) || !double.IsFinite(minWidth) || !double.IsFinite(minHeight) ||
            !double.IsFinite(occupancy) || workAreaWidthPixels <= 0 || workAreaHeightPixels <= 0 ||
            scalingFactor <= 0 || minWidth <= 0 || minHeight <= 0 || occupancy <= 0 || occupancy > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(workAreaWidthPixels), "Sizing values must be finite and positive.");
        }

        if (Math.Abs(minWidth / minHeight - AspectRatio) > 0.001d)
        {
            throw new ArgumentOutOfRangeException(nameof(minHeight), "Minimum bounds must preserve the 16:9 ratio.");
        }

        var availableWidth = workAreaWidthPixels / scalingFactor;
        var availableHeight = workAreaHeightPixels / scalingFactor;
        var maxWidth = Math.Min(availableWidth, availableHeight * AspectRatio);
        var maxHeight = maxWidth / AspectRatio;
        if (maxWidth < minWidth || maxHeight < minHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(workAreaWidthPixels), "The work area is smaller than the minimum window bounds.");
        }

        var initialWidth = Math.Min(availableWidth * occupancy, availableHeight * occupancy * AspectRatio);
        initialWidth = Math.Clamp(initialWidth, minWidth, maxWidth);
        var initialHeight = initialWidth / AspectRatio;
        var x = (int)Math.Round(workAreaX + (workAreaWidthPixels - initialWidth * scalingFactor) / 2d);
        var y = (int)Math.Round(workAreaY + (workAreaHeightPixels - initialHeight * scalingFactor) / 2d);

        return new WindowLaunchBounds(initialWidth, initialHeight, maxWidth, maxHeight, x, y);
    }

    public static WindowResizeBounds PreserveAspectRatio(
        double requestedWidth,
        double requestedHeight,
        bool widthIsDriver,
        double minWidth,
        double maxWidth)
    {
        if (!double.IsFinite(requestedWidth) || !double.IsFinite(requestedHeight) ||
            !double.IsFinite(minWidth) || double.IsNaN(maxWidth) || requestedWidth <= 0 ||
            requestedHeight <= 0 || minWidth <= 0 || maxWidth < minWidth)
        {
            throw new ArgumentOutOfRangeException(nameof(requestedWidth), "Resize bounds must be valid positive dimensions.");
        }

        var minHeight = minWidth / AspectRatio;
        var maxHeight = maxWidth / AspectRatio;
        if (widthIsDriver)
        {
            var width = Math.Clamp(requestedWidth, minWidth, maxWidth);
            return new WindowResizeBounds(width, width / AspectRatio);
        }

        var height = Math.Clamp(requestedHeight, minHeight, maxHeight);
        return new WindowResizeBounds(height * AspectRatio, height);
    }

    public static PixelPoint ClampPositionToWorkArea(
        int x,
        int y,
        double logicalWidth,
        double logicalHeight,
        int workAreaX,
        int workAreaY,
        int workAreaWidthPixels,
        int workAreaHeightPixels,
        double scalingFactor)
    {
        var scale = double.IsFinite(scalingFactor) && scalingFactor > 0 ? scalingFactor : 1d;
        var safeWidth = double.IsFinite(logicalWidth) && logicalWidth > 0 ? logicalWidth : 0d;
        var safeHeight = double.IsFinite(logicalHeight) && logicalHeight > 0 ? logicalHeight : 0d;
        var safeAreaWidth = Math.Max(1, workAreaWidthPixels);
        var safeAreaHeight = Math.Max(1, workAreaHeightPixels);

        var windowWidthPx = Math.Clamp((int)Math.Round(safeWidth * scale), 1, safeAreaWidth);
        var windowHeightPx = Math.Clamp((int)Math.Round(safeHeight * scale), 1, safeAreaHeight);
        var maxX = workAreaX + Math.Max(0, safeAreaWidth - windowWidthPx);
        var maxY = workAreaY + Math.Max(0, safeAreaHeight - windowHeightPx);

        return new PixelPoint(
            Math.Clamp(x, workAreaX, maxX),
            Math.Clamp(y, workAreaY, maxY));
    }

    public static WindowLaunchBounds RestorePlacement(
        DeskMate.Application.WindowPlacement saved,
        double workAreaX,
        double workAreaY,
        double workAreaWidthPixels,
        double workAreaHeightPixels,
        double scalingFactor,
        double minWidth,
        double minHeight)
    {
        if (!double.IsFinite(workAreaX) || !double.IsFinite(workAreaY) ||
            !double.IsFinite(workAreaWidthPixels) || !double.IsFinite(workAreaHeightPixels) ||
            !double.IsFinite(scalingFactor) || !double.IsFinite(minWidth) || !double.IsFinite(minHeight) ||
            workAreaWidthPixels <= 0 || workAreaHeightPixels <= 0 ||
            scalingFactor <= 0 || minWidth <= 0 || minHeight <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(workAreaWidthPixels), "Work area and minimum bounds must be finite and positive.");
        }

        var availableWidth = workAreaWidthPixels / scalingFactor;
        var availableHeight = workAreaHeightPixels / scalingFactor;
        var maxWidth = Math.Max(minWidth, availableWidth);
        var maxHeight = Math.Max(minHeight, availableHeight);

        var clampedWidth = double.IsFinite(saved.Width) && saved.Width > 0
            ? Math.Clamp(saved.Width, minWidth, maxWidth)
            : minWidth;
        var clampedHeight = double.IsFinite(saved.Height) && saved.Height > 0
            ? Math.Clamp(saved.Height, minHeight, maxHeight)
            : minHeight;

        var clampedPos = ClampPositionToWorkArea(
            saved.X,
            saved.Y,
            clampedWidth,
            clampedHeight,
            (int)Math.Round(workAreaX),
            (int)Math.Round(workAreaY),
            (int)Math.Round(workAreaWidthPixels),
            (int)Math.Round(workAreaHeightPixels),
            scalingFactor);

        return new WindowLaunchBounds(clampedWidth, clampedHeight, maxWidth, maxHeight, clampedPos.X, clampedPos.Y);
    }

    public static bool ShouldPersistPlacement(
        int x,
        int y,
        double logicalWidth,
        double logicalHeight,
        WindowState state,
        bool isVisible,
        int workAreaX,
        int workAreaY,
        int workAreaWidthPixels,
        int workAreaHeightPixels,
        double scalingFactor)
    {
        if (!isVisible ||
            state != WindowState.Normal ||
            !double.IsFinite(logicalWidth) ||
            !double.IsFinite(logicalHeight) ||
            logicalWidth <= 0 ||
            logicalHeight <= 0 ||
            workAreaWidthPixels <= 0 ||
            workAreaHeightPixels <= 0)
        {
            return false;
        }

        var scale = double.IsFinite(scalingFactor) && scalingFactor > 0 ? scalingFactor : 1d;
        var widthPx = Math.Max(1, (int)Math.Round(logicalWidth * scale));
        var heightPx = Math.Max(1, (int)Math.Round(logicalHeight * scale));
        var windowRight = (long)x + widthPx;
        var windowBottom = (long)y + heightPx;
        var areaRight = (long)workAreaX + workAreaWidthPixels;
        var areaBottom = (long)workAreaY + workAreaHeightPixels;

        return windowRight > workAreaX &&
               x < areaRight &&
               windowBottom > workAreaY &&
               y < areaBottom;
    }
}
