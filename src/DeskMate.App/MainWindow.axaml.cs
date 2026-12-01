using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using DeskMate.Application;
using DeskMate.Domain;
using DeskMate.App.Views;
using DeskMate.App.Views.Installer;
using DeskMate.App.Views.Previews;
using System.Diagnostics;

namespace DeskMate.App;

public partial class MainWindow : Window
{
    private readonly MockUiStateStore _mockState = new();
    private readonly HomeView _homeView;
    private readonly HistoryView _historyView;
    private readonly AboutView _aboutView;
    private readonly NavigationHistory _navigationHistory = new();
    private ResponsiveState _responsiveState;
    private static readonly string[] PrimaryTabs = ["Home", "Model", "Capture", "History", "Settings", "About"];

    internal MockUiStateStore SharedStateStore => _mockState;

    public MainWindow()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(Header, KeyboardNavigationMode.Local);
        KeyboardNavigation.SetTabNavigation(PageContent, KeyboardNavigationMode.Local);
        _navigationHistory.Navigate("Home");
        AddHandler(KeyDownEvent, OnNavigationKeyDown, RoutingStrategies.Tunnel);
        AddHandler(PointerPressedEvent, OnNavigationPointerPressed, RoutingStrategies.Tunnel);

#if DEBUG
        AddHandler(KeyDownEvent, OnMockPreviewKeyDown, RoutingStrategies.Tunnel);
        Debug.WriteLine("DeskMate mock previews: Ctrl+Shift+F12 opens Installer; Ctrl+Shift+F11 opens Tray Menu preview.");
#endif

        _homeView = new HomeView();
        _homeView.Initialize(_mockState);
        _homeView.SetNavigationHandler(tab => NavigateTo(tab));
        _historyView = new HistoryView();
        _historyView.Initialize(_mockState);
        _aboutView = new AboutView();
        PageContent.Content = _homeView;
        UpdateNavigationAccessibility("Home");

        ConfigureScreenBounds();

        var versionText = AboutView.FormatAssemblyVersion(typeof(MainWindow).Assembly.GetName().Version);
        _aboutView.Initialize(versionText);

        UpdateResponsiveState(Width, Height);

        _mockState.SettingsChanged += OnSharedSettingsChanged;
        SyncOverlayAppearance(_mockState.Settings);
    }

    private void OnSharedSettingsChanged(AppSettings settings)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            SyncOverlayAppearance(settings);
        }
        else
        {
            Dispatcher.UIThread.Post(() => SyncOverlayAppearance(settings));
        }
    }

    private static void SyncOverlayAppearance(AppSettings settings) =>
        Views.Overlay.SessionOverlayWindow.SetSessionAppearance(
            settings.SessionIconOpacity.Value,
            settings.SessionIconSize.Value,
            settings.SessionIconColor);

    private void ConfigureScreenBounds()
    {
        var screen = Screens.Primary;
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
            bounds = WindowSizing.CalculateInitialBounds(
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

        // Allow smooth unrestricted resizing within the usable display work area while opening 16:9 centered.
        MaxWidth = Math.Max(MinWidth, workArea.Width / scale);
        MaxHeight = Math.Max(MinHeight, workArea.Height / scale);
        Width = bounds.Width;
        Height = bounds.Height;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Position = new PixelPoint(bounds.PositionX, bounds.PositionY);
    }

    private void OnNavigationTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button selectedTab || selectedTab.Tag is not string tabName)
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
            var preview = new InstallerWindow(_mockState.Providers);
            var result = await preview.ShowDialog<InstallerWizardResult?>(this);
            if (result == InstallerWizardResult.Finished)
            {
                NavigateTo("Home");
            }

            HomeTab.Focus();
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
    }

    private void OnNavigationKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || ModalDimOverlay.IsVisible || IsTextEntryFocused() || IsShortcutRecordingActive())
        {
            return;
        }

        var modifiers = e.KeyModifiers;
        if (modifiers == (KeyModifiers.Control | KeyModifiers.Alt) &&
            ShortcutRecordingLogic.TryGetShortcutCharacter(e.Key, out var shortcutKey) &&
            shortcutKey == _mockState.Settings.Shortcut.Key)
        {
            e.Handled = true;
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

        if (modifiers == KeyModifiers.Control && TryGetTabFromNumberKey(e.Key, out var tab))
        {
            NavigateTo(tab);
            e.Handled = true;
        }
    }

    private void OnNavigationPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (ModalDimOverlay.IsVisible || IsShortcutRecordingActive() || IsShortcutRecordingFocused())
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
        var index = Array.IndexOf(PrimaryTabs, _navigationHistory.Current ?? "Home");
        var next = (index + (reverse ? PrimaryTabs.Length - 1 : 1)) % PrimaryTabs.Length;
        NavigateTo(PrimaryTabs[next]);
    }

    private static bool TryGetTabFromNumberKey(Key key, out string tab)
    {
        var index = key switch
        {
            Key.D1 or Key.NumPad1 => 0,
            Key.D2 or Key.NumPad2 => 1,
            Key.D3 or Key.NumPad3 => 2,
            Key.D4 or Key.NumPad4 => 3,
            Key.D5 or Key.NumPad5 => 4,
            Key.D6 or Key.NumPad6 => 5,
            _ => -1
        };

        tab = index >= 0 ? PrimaryTabs[index] : string.Empty;
        return index >= 0;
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
        view.Initialize(_mockState, this);
        return view;
    }

    private Control CreateCaptureView()
    {
        var view = new CaptureView();
        view.Initialize(_mockState);
        return view;
    }

    private Control CreateSettingsView()
    {
        var view = new SettingsView();
        view.Initialize(_mockState, this);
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
        WindowState = WindowState.Minimized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        Close();
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        if (PageContent.Content is SettingsView currentSettingsView)
        {
            currentSettingsView.CloseTemporaryOpacityPreview();
        }

        base.OnClosing(e);
        if (!e.Cancel)
        {
            _mockState.SettingsChanged -= OnSharedSettingsChanged;
            Views.Overlay.SessionOverlayWindow.CloseAllOpenOverlays();
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnResizeZonePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || sender is not Border { Tag: string edgeName })
        {
            return;
        }

        var edge = edgeName switch
        {
            "North" => WindowEdge.North,
            "South" => WindowEdge.South,
            "East" => WindowEdge.East,
            "West" => WindowEdge.West,
            "NorthWest" => WindowEdge.NorthWest,
            "NorthEast" => WindowEdge.NorthEast,
            "SouthWest" => WindowEdge.SouthWest,
            "SouthEast" => WindowEdge.SouthEast,
            _ => (WindowEdge?)null
        };
        if (edge is { } resizeEdge)
        {
            e.Handled = true;
            BeginResizeDrag(resizeEdge, e);
        }
    }

    public void SetModalDimOverlayVisible(bool visible) => ModalDimOverlay.IsVisible = visible;

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        // Never mutate Width/Height here: fighting native OS DWM resize causes jagged stutter.
        UpdateResponsiveState(e.NewSize.Width, e.NewSize.Height);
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
    private static readonly Bitmap IconBitmap = LoadBitmap();
    private static readonly WindowIcon SharedIcon = new(IconBitmap);

    public static void Apply(Window window) => window.Icon = SharedIcon;

    private static Bitmap LoadBitmap()
    {
        using var stream = AssetLoader.Open(new Uri("avares://DeskMate.App/Assets/Brand/DeskMateTaskbarIcon256.png"));
        return new Bitmap(stream);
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
}
