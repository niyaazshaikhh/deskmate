using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using DeskMate.App.Motion;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Domain;

namespace DeskMate.App.Views.Overlay;

public readonly record struct OverlayDisplayBounds(
    int WorkAreaX,
    int WorkAreaY,
    int WorkAreaWidth,
    int WorkAreaHeight,
    double Scaling);

public readonly record struct OverlayScaledMetrics(
    int SizePercent,
    double TileSize,
    double CornerRadius,
    double MarkWidth,
    double MarkHeight,
    double MarkBottomMargin,
    double DotSize,
    double DotMargin,
    double DotStrokeThickness);

public readonly record struct OverlayAppearanceState(
    int OpacityPercent,
    int SizePercent,
    OverlayIconColor Color);

public readonly record struct OverlayDragOutcome(
    PixelPoint FinalPosition,
    bool PersistedToStore,
    bool ShouldActivateOwner,
    bool ShouldRestoreOwnerWindow,
    bool ShouldResumePreviewAutoHide);

/// <summary>A package-free, unowned, process-local Avalonia preview of the Active-session mark.</summary>
public partial class SessionOverlayWindow : Window
{
    public const double BaseIconSize = 56;
    public const double IconSize = BaseIconSize;

    private static readonly IBrush WhiteTileBackground = new SolidColorBrush(Color.Parse("#FAFBFD"));
    private static readonly IBrush WhiteTileBorder = new SolidColorBrush(Color.Parse("#D7DDE7"));
    private static readonly IBrush BlackTileBackground = new SolidColorBrush(Color.Parse("#1B1E24"));
    private static readonly IBrush BlackTileBorder = new SolidColorBrush(Color.Parse("#3B414C"));
    private static readonly IBrush MarkBlackBrush = new SolidColorBrush(Color.Parse("#000000"));
    private static readonly IBrush MarkWhiteBrush = new SolidColorBrush(Color.Parse("#FFFFFF"));

    private static readonly List<SessionOverlayWindow> OpenOverlays = [];
    private static PixelPoint? _lastPosition;
    private static int _sessionOpacityPercent = OpacityPercent.Maximum;
    private static int _sessionSizePercent = OverlaySizePercent.Default;
    private static OverlayIconColor _sessionColor = OverlayIconColor.White;

    private readonly Window? _referenceWindow;
    private readonly MockUiStateStore? _stateStore;
    private readonly IClassicDesktopStyleApplicationLifetime? _desktopLifetime;
    private readonly DesktopShellActionHandler? _shellActions;
    private readonly bool _requireCaptureExclusion;
    private readonly Func<nint, bool>? _excludeOverlayOverride;
    private readonly bool? _x64VerifiedOverride;
    private readonly Architecture? _architectureOverride;
    private OverlayAppearanceState _currentAppearance;
    private bool _exclusionRevealReady;
    private bool _dragging;
    private bool _isClosing;
    private bool _isClosed;

    public bool IsTemporaryPreview { get; }
    public bool IsCaptureExclusionVerified { get; private set; }
    public bool IsClosed => _isClosed;

#if DEBUG
    internal static string? LastOverlayDebugStatus { get; set; }
#endif

    public bool IsContextMenuOpen => OverlayContextMenu.IsOpen;

    public static event Action<double>? SessionOpacityChanged;
    public static event Action<OverlayAppearanceState>? SessionAppearanceChanged;
    public event EventHandler? DragStarted;
    public event EventHandler? DragCompleted;
    public event EventHandler? ContextMenuOpened;
    public event EventHandler? ContextMenuClosed;

    public static bool HasActiveSessionOverlay =>
        OpenOverlays.Any(window => !window.IsTemporaryPreview && !window._isClosing && window.IsVisible) ||
        (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
         desktop.Windows.OfType<SessionOverlayWindow>().Any(window => !window.IsTemporaryPreview && !window._isClosing && window.IsVisible));

    public SessionOverlayWindow() : this(null)
    {
    }

    public SessionOverlayWindow(
        Window? owner,
        bool isTemporaryPreview = false,
        MockUiStateStore? stateStore = null,
        DesktopShellActionHandler? shellActions = null,
        bool requireCaptureExclusion = false)
        : this(
            owner,
            isTemporaryPreview,
            stateStore,
            shellActions,
            requireCaptureExclusion,
            excludeOverlayOverride: null,
            x64VerifiedOverride: null)
    {
    }

    internal SessionOverlayWindow(
        Window? owner,
        bool isTemporaryPreview,
        MockUiStateStore? stateStore,
        DesktopShellActionHandler? shellActions,
        bool requireCaptureExclusion,
        Func<nint, bool>? excludeOverlayOverride,
        bool? x64VerifiedOverride,
        Architecture? architectureOverride = null)
    {
        _referenceWindow = owner;
        _stateStore = stateStore ?? (owner as MainWindow)?.SharedStateStore;
        _desktopLifetime = Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        _shellActions = shellActions
            ?? (owner as MainWindow)?.ShellActions
            ?? (Avalonia.Application.Current as App)?.ShellActions
            ?? (_desktopLifetime?.MainWindow as MainWindow)?.ShellActions;
        _requireCaptureExclusion = requireCaptureExclusion && !isTemporaryPreview;
        _excludeOverlayOverride = excludeOverlayOverride;
        _x64VerifiedOverride = x64VerifiedOverride;
        _architectureOverride = architectureOverride;
        IsTemporaryPreview = isTemporaryPreview;
        InitializeComponent();
        OverlayTile.IsHitTestVisible = true;
        if (isTemporaryPreview)
        {
            AutomationProperties.SetName(
                OverlayTile,
                "DeskMate session overlay preview. Drag to reposition or right-click for window actions.");
        }

        UpdateContextMenuState();
        if (_shellActions is not null)
        {
            _shellActions.SessionStateChanged += OnShellSessionStateChanged;
        }

        var initialAppearance = _stateStore is not null
            ? new OverlayAppearanceState(
                _stateStore.Settings.SessionIconOpacity.Value,
                _stateStore.Settings.SessionIconSize.Value,
                _stateStore.Settings.SessionIconColor)
            : new OverlayAppearanceState(_sessionOpacityPercent, _sessionSizePercent, _sessionColor);

        ApplyAppearance(initialAppearance, reclampToScreen: false);

        AddHandler(
            PointerReleasedEvent,
            OnWindowPointerReleased,
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            handledEventsToo: true);
        Opened += OnOverlayOpened;
        Closed += OnOverlayClosed;
        SessionAppearanceChanged += OnSessionAppearanceChanged;
        if (_referenceWindow is not null)
        {
            _referenceWindow.Closed += OnReferenceWindowClosed;
        }

        if (_desktopLifetime is not null)
        {
            _desktopLifetime.ShutdownRequested += OnApplicationShutdownRequested;
        }

        var savedPosition = ResolveSavedPosition(_stateStore);
        var initialScreen = savedPosition is { } saved
            ? Screens.ScreenFromPoint(saved) ?? ResolveScreenForReferenceOrPrimary()
            : ResolveScreenForReferenceOrPrimary();
        if (initialScreen is null)
        {
            Position = savedPosition ?? PixelPoint.Origin;
            return;
        }

        var display = CreateDisplayBounds(initialScreen);
        if (CanFitOverlay(display, initialAppearance.SizePercent))
        {
            var resolvedPosition = ResolveInitialPosition(savedPosition, display, initialAppearance.SizePercent);
            Position = resolvedPosition;
            if (savedPosition is { } previousSaved && previousSaved != resolvedPosition)
            {
                _stateStore?.SetSessionOverlayPosition(resolvedPosition.X, resolvedPosition.Y);
            }
        }
        else
        {
            Position = new PixelPoint(display.WorkAreaX, display.WorkAreaY);
        }
    }

    /// <summary>Computes proportional tile, corner radius, mark, and status-dot metrics for a size percentage.</summary>
    public static OverlayScaledMetrics CalculateScaledDimensions(int sizePercent)
    {
        var clamped = Math.Clamp(sizePercent, OverlaySizePercent.Minimum, OverlaySizePercent.Maximum);
        var tileSize = Math.Round(BaseIconSize * clamped / 100d, 2);
        var ratio = tileSize / BaseIconSize;
        var markWidth = Math.Round(48d * ratio, 2);
        var markHeight = Math.Round(markWidth * (8500d / 11000d), 2);
        return new OverlayScaledMetrics(
            SizePercent: clamped,
            TileSize: tileSize,
            CornerRadius: Math.Round(15d * ratio, 2),
            MarkWidth: markWidth,
            MarkHeight: markHeight,
            MarkBottomMargin: Math.Round(1.75d * ratio, 2),
            DotSize: Math.Round(10.5d * ratio, 2),
            DotMargin: Math.Round(3.5d * ratio, 2),
            DotStrokeThickness: Math.Round(Math.Max(1.25d, 1.75d * ratio), 2));
    }

    /// <summary>Closes all open unowned overlay windows so DeskMate exits cleanly on shutdown.</summary>
    public static int CloseAllOpenOverlays() => CloseMatchingOverlays(includeActive: true, includePreview: true);

    /// <summary>Closes only temporary preview overlays without disturbing an active-session overlay.</summary>
    public static int CloseTemporaryPreviewOverlays() => CloseMatchingOverlays(includeActive: false, includePreview: true);

    private static int CloseMatchingOverlays(bool includeActive, bool includePreview)
    {
        var targets = new HashSet<SessionOverlayWindow>(OpenOverlays);
        if (Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            foreach (var window in desktop.Windows.OfType<SessionOverlayWindow>())
            {
                targets.Add(window);
            }
        }

        var closedCount = 0;
        foreach (var overlay in targets)
        {
            if ((overlay.IsTemporaryPreview && includePreview) || (!overlay.IsTemporaryPreview && includeActive))
            {
                closedCount++;
                overlay.Close();
            }
        }

        return closedCount;
    }

    public static void SetSessionOpacity(int percent)
    {
        var clamped = Math.Clamp(percent, OpacityPercent.Minimum, OpacityPercent.Maximum);
        _sessionOpacityPercent = clamped;
        SessionOpacityChanged?.Invoke(clamped / 100d);
        SessionAppearanceChanged?.Invoke(new OverlayAppearanceState(_sessionOpacityPercent, _sessionSizePercent, _sessionColor));
    }

    public static void SetSessionAppearance(int opacityPercent, int sizePercent, OverlayIconColor color)
    {
        var clampedOpacity = Math.Clamp(opacityPercent, OpacityPercent.Minimum, OpacityPercent.Maximum);
        var clampedSize = Math.Clamp(sizePercent, OverlaySizePercent.Minimum, OverlaySizePercent.Maximum);
        var opacityChanged = _sessionOpacityPercent != clampedOpacity;
        _sessionOpacityPercent = clampedOpacity;
        _sessionSizePercent = clampedSize;
        _sessionColor = color;
        if (opacityChanged)
        {
            SessionOpacityChanged?.Invoke(clampedOpacity / 100d);
        }

        SessionAppearanceChanged?.Invoke(new OverlayAppearanceState(clampedOpacity, clampedSize, color));
    }

    /// <summary>Clamps a pixel-space overlay rectangle to a display's usable work area.</summary>
    public static PixelPoint ClampPosition(
        int x,
        int y,
        int workAreaX,
        int workAreaY,
        int workAreaWidth,
        int workAreaHeight,
        int overlayWidth,
        int overlayHeight)
    {
        if (workAreaWidth <= 0 || workAreaHeight <= 0 || overlayWidth <= 0 || overlayHeight <= 0 ||
            overlayWidth > workAreaWidth || overlayHeight > workAreaHeight)
        {
            throw new ArgumentOutOfRangeException(nameof(workAreaWidth), "The overlay must fit inside a positive work area.");
        }

        var maximumX = workAreaX + workAreaWidth - overlayWidth;
        var maximumY = workAreaY + workAreaHeight - overlayHeight;
        return new PixelPoint(Math.Clamp(x, workAreaX, maximumX), Math.Clamp(y, workAreaY, maximumY));
    }

    /// <summary>Clamps an overlay origin to the supplied display work area at its DPI scale and configured icon size.</summary>
    public static PixelPoint ClampToDisplay(
        PixelPoint position,
        OverlayDisplayBounds display,
        int sizePercent = OverlaySizePercent.Default)
    {
        var scale = NormalizeScale(display.Scaling);
        var sizePixels = ToPixels(CalculateScaledDimensions(sizePercent).TileSize, scale);
        return ClampPosition(
            position.X,
            position.Y,
            display.WorkAreaX,
            display.WorkAreaY,
            display.WorkAreaWidth,
            display.WorkAreaHeight,
            sizePixels,
            sizePixels);
    }

    /// <summary>Resolves the initial overlay position, reusing and clamping saved coordinates or defaulting below caption controls.</summary>
    public static PixelPoint ResolveInitialPosition(
        PixelPoint? savedPosition,
        OverlayDisplayBounds display,
        int sizePercent = OverlaySizePercent.Default)
    {
        if (savedPosition is { } saved)
        {
            return ClampToDisplay(saved, display, sizePercent);
        }

        var scale = NormalizeScale(display.Scaling);
        var sizePixels = ToPixels(CalculateScaledDimensions(sizePercent).TileSize, scale);
        var x = display.WorkAreaX + display.WorkAreaWidth - sizePixels - ToPixels(24, scale);
        var y = display.WorkAreaY + ToPixels(88, scale);
        return ClampToDisplay(new PixelPoint(x, y), display, sizePercent);
    }

    public static PixelPoint ResolveInitialPosition(MockUiStateStore? stateStore, OverlayDisplayBounds display) =>
        ResolveInitialPosition(
            stateStore?.SessionOverlayPosition is { } saved ? new PixelPoint(saved.X, saved.Y) : null,
            display,
            stateStore?.Settings.SessionIconSize.Value ?? OverlaySizePercent.Default);

    /// <summary>Clamps a finished overlay move to the target display and persists it once in the mock store.</summary>
    public static PixelPoint CommitDraggedPosition(
        PixelPoint rawPosition,
        OverlayDisplayBounds display,
        MockUiStateStore? stateStore)
    {
        var sizePercent = stateStore?.Settings.SessionIconSize.Value ?? OverlaySizePercent.Default;
        var clamped = ClampToDisplay(rawPosition, display, sizePercent);
        stateStore?.SetSessionOverlayPosition(clamped.X, clamped.Y);
        return clamped;
    }

    /// <summary>
    /// Evaluates drag completion for an unowned overlay: clamps onto the target display, persists
    /// once in the mock store, and never activates, shows, or restores the main window.
    /// </summary>
    public static OverlayDragOutcome EvaluateDragOutcome(
        PixelPoint rawPosition,
        OverlayDisplayBounds? display,
        MockUiStateStore? stateStore,
        bool isTemporaryPreview,
        int? sizePercentOverride = null)
    {
        var sizePercent = sizePercentOverride ?? stateStore?.Settings.SessionIconSize.Value ?? OverlaySizePercent.Default;
        var finalPosition = display is { } bounds && CanFitOverlay(bounds, sizePercent)
            ? ClampToDisplay(rawPosition, bounds, sizePercent)
            : rawPosition;
        var persisted = stateStore?.SetSessionOverlayPosition(finalPosition.X, finalPosition.Y) ?? false;
        return new OverlayDragOutcome(
            FinalPosition: finalPosition,
            PersistedToStore: persisted,
            ShouldActivateOwner: false,
            ShouldRestoreOwnerWindow: false,
            ShouldResumePreviewAutoHide: isTemporaryPreview);
    }

    private void OnOverlayPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var point = e.GetCurrentPoint(this);
        if (!OverlayPointerPolicy.ShouldBeginDrag(
                point.Properties.PointerUpdateKind,
                point.Properties.IsLeftButtonPressed,
                _dragging))
        {
            return;
        }

        _dragging = true;
        DragStarted?.Invoke(this, EventArgs.Empty);
        e.Handled = true;
        BeginMoveDrag(e);

        if (e.Pointer.Type == PointerType.Mouse)
        {
            Dispatcher.UIThread.Post(CompleteDrag, DispatcherPriority.Input);
        }
    }

    private void OnOverlayContextMenuOpening(object? sender, CancelEventArgs e)
    {
        UpdateContextMenuState();
    }

    private void OnOverlayContextMenuOpened(object? sender, RoutedEventArgs e)
    {
        UpdateContextMenuState();
        ContextMenuOpened?.Invoke(this, EventArgs.Empty);
    }

    private void OnOverlayContextMenuClosed(object? sender, RoutedEventArgs e)
    {
        ContextMenuClosed?.Invoke(this, EventArgs.Empty);
    }

    private void OnOpenDeskMateMenuItemClick(object? sender, RoutedEventArgs e)
    {
        OverlayContextMenu.Close();
        _shellActions?.OpenMainWindow();
    }

    private void OnStopSessionMenuItemClick(object? sender, RoutedEventArgs e)
    {
        OverlayContextMenu.Close();
        _shellActions?.StopSession(IsTemporaryPreview);
        UpdateContextMenuState();
    }

    private void OnCloseDeskMateMenuItemClick(object? sender, RoutedEventArgs e)
    {
        OverlayContextMenu.Close();
        _shellActions?.CloseApplicationCompletely();
    }

    private void OnShellSessionStateChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateContextMenuState();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateContextMenuState);
        }
    }

    public void UpdateContextMenuState()
    {
        var canStop = !IsTemporaryPreview && (_shellActions?.CanStopForOverlay(IsTemporaryPreview) ?? false);
        StopSessionMenuItem.IsEnabled = canStop;
        AutomationProperties.SetName(
            StopSessionMenuItem,
            canStop
                ? "Stop Session"
                : IsTemporaryPreview
                    ? "Stop Session, unavailable during preview"
                    : "Stop Session, unavailable");
    }

    private void OnWindowPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (_dragging)
        {
            CompleteDrag();
        }
    }

    private void CompleteDrag()
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        var outcome = ClampAndPersistCurrentPosition();
        if (Position != outcome.FinalPosition)
        {
            Position = outcome.FinalPosition;
        }

        DragCompleted?.Invoke(this, EventArgs.Empty);
    }

    private OverlayDragOutcome ClampAndPersistCurrentPosition()
    {
        var screen = ResolveScreenForWindow();
        OverlayDisplayBounds? display = screen is null ? null : CreateDisplayBounds(screen);
        var sizePercent = _currentAppearance.SizePercent;
        var outcome = EvaluateDragOutcome(Position, display, _stateStore, IsTemporaryPreview, sizePercent);
        if (_stateStore is null)
        {
            _lastPosition = outcome.FinalPosition;
        }

        return outcome;
    }

    private void OnSessionAppearanceChanged(OverlayAppearanceState state)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyAppearance(state, reclampToScreen: IsVisible && !_dragging);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ApplyAppearance(state, reclampToScreen: IsVisible && !_dragging));
        }
    }

    private void ApplyAppearance(OverlayAppearanceState state, bool reclampToScreen)
    {
        var clampedState = new OverlayAppearanceState(
            Math.Clamp(state.OpacityPercent, OpacityPercent.Minimum, OpacityPercent.Maximum),
            Math.Clamp(state.SizePercent, OverlaySizePercent.Minimum, OverlaySizePercent.Maximum),
            state.Color);
        var sizeChanged = _currentAppearance.SizePercent != clampedState.SizePercent;
        _currentAppearance = clampedState;

        Opacity = Math.Clamp(clampedState.OpacityPercent / 100d, 0d, 1d);
        var holdRootHidden = _requireCaptureExclusion && !_exclusionRevealReady;
        OverlayTile.IsVisible = !holdRootHidden;
        OverlayTile.Opacity = holdRootHidden ? 0d : 1d;

        var metrics = CalculateScaledDimensions(clampedState.SizePercent);
        MinWidth = 0;
        MinHeight = 0;
        MaxWidth = double.PositiveInfinity;
        MaxHeight = double.PositiveInfinity;
        Width = metrics.TileSize;
        Height = metrics.TileSize;
        MinWidth = metrics.TileSize;
        MinHeight = metrics.TileSize;
        MaxWidth = metrics.TileSize;
        MaxHeight = metrics.TileSize;

        OverlayTile.CornerRadius = new CornerRadius(metrics.CornerRadius);
        MarkViewbox.Width = metrics.MarkWidth;
        MarkViewbox.Height = metrics.MarkHeight;
        MarkViewbox.Margin = new Thickness(0, 0, 0, metrics.MarkBottomMargin);
        StatusDot.Width = metrics.DotSize;
        StatusDot.Height = metrics.DotSize;
        StatusDot.Margin = new Thickness(0, 0, metrics.DotMargin, metrics.DotMargin);
        StatusDot.StrokeThickness = metrics.DotStrokeThickness;

        if (clampedState.Color == OverlayIconColor.Black)
        {
            OverlayTile.Background = BlackTileBackground;
            OverlayTile.BorderBrush = BlackTileBorder;
            MarkBodyPath.Fill = MarkWhiteBrush;
            MarkLeftEyePath.Fill = MarkBlackBrush;
            MarkRightEyePath.Fill = MarkBlackBrush;
            StatusDot.Stroke = BlackTileBackground;
        }
        else
        {
            OverlayTile.Background = WhiteTileBackground;
            OverlayTile.BorderBrush = WhiteTileBorder;
            MarkBodyPath.Fill = MarkBlackBrush;
            MarkLeftEyePath.Fill = MarkWhiteBrush;
            MarkRightEyePath.Fill = MarkWhiteBrush;
            StatusDot.Stroke = WhiteTileBackground;
        }

        if (reclampToScreen && sizeChanged)
        {
            ApplyClampedCurrentPosition(persistIfChanged: true);
        }
    }

    private void ApplyClampedCurrentPosition(bool persistIfChanged)
    {
        var screen = ResolveScreenForWindow();
        if (screen is null)
        {
            return;
        }

        var display = CreateDisplayBounds(screen);
        if (!CanFitOverlay(display, _currentAppearance.SizePercent))
        {
            return;
        }

        var clampedPosition = ClampToDisplay(Position, display, _currentAppearance.SizePercent);
        if (Position != clampedPosition)
        {
            Position = clampedPosition;
            if (persistIfChanged)
            {
                _stateStore?.SetSessionOverlayPosition(clampedPosition.X, clampedPosition.Y);
            }
        }
    }

    private Screen? ResolveScreenForReferenceOrPrimary() =>
        _referenceWindow is null
            ? Screens.Primary
            : _referenceWindow.Screens.ScreenFromWindow(_referenceWindow) ?? _referenceWindow.Screens.Primary;

    private Screen? ResolveScreenForWindow() =>
        Screens.ScreenFromWindow(this)
        ?? Screens.ScreenFromPoint(Position)
        ?? ResolveScreenForReferenceOrPrimary();

    private PixelPoint? ResolveSavedPosition(MockUiStateStore? stateStore)
    {
        if (stateStore is not null)
        {
            return stateStore.SessionOverlayPosition is { } saved
                ? new PixelPoint(saved.X, saved.Y)
                : null;
        }

        return _lastPosition;
    }

    private static OverlayDisplayBounds CreateDisplayBounds(Screen screen) =>
        new(
            screen.WorkingArea.X,
            screen.WorkingArea.Y,
            screen.WorkingArea.Width,
            screen.WorkingArea.Height,
            NormalizeScale(screen.Scaling));

    private static bool CanFitOverlay(OverlayDisplayBounds display, int sizePercent)
    {
        var sizePixels = ToPixels(CalculateScaledDimensions(sizePercent).TileSize, NormalizeScale(display.Scaling));
        return display.WorkAreaWidth >= sizePixels && display.WorkAreaHeight >= sizePixels;
    }

    private static double NormalizeScale(double scaling) =>
        double.IsFinite(scaling) && scaling > 0 ? scaling : 1d;

    private void OnOverlayOpened(object? sender, EventArgs e)
    {
        IsCaptureExclusionVerified = false;
        _exclusionRevealReady = false;
        var win32Error = 0;
        uint actualAffinity = 0;
        var hwnd = TryGetPlatformHandle()?.Handle ?? nint.Zero;
        if (OperatingSystem.IsWindows() && hwnd != nint.Zero)
        {
            Capture.WindowsWindowPickerService.HideFromAltTabAndTaskView(hwnd);
        }

        if (_excludeOverlayOverride is not null)
        {
            IsCaptureExclusionVerified = _excludeOverlayOverride(hwnd);
            actualAffinity = IsCaptureExclusionVerified ? Capture.WindowsScreenCaptureService.WdaExcludeFromCapture : 0u;
        }
        else if (OperatingSystem.IsWindows() && hwnd != nint.Zero)
        {
            IsCaptureExclusionVerified = Capture.WindowsScreenCaptureService.TryExcludeOverlay(hwnd, out win32Error, out actualAffinity);
        }

        var architecture = _architectureOverride ?? RuntimeInformation.ProcessArchitecture;
        var configuredOpacity = _currentAppearance.OpacityPercent / 100d;
        var transition = _x64VerifiedOverride is { } x64Override
            ? OverlayCaptureExclusionPolicy.EvaluateOpenedVerificationCore(
                architecture,
                _requireCaptureExclusion,
                IsCaptureExclusionVerified,
                IsTemporaryPreview,
                configuredOpacity,
                x64Override,
                OverlayCaptureExclusionPolicy.IsDebugArm64OverrideEnabled())
            : OverlayCaptureExclusionPolicy.EvaluateOpenedVerification(
                architecture,
                _requireCaptureExclusion,
                IsCaptureExclusionVerified,
                IsTemporaryPreview,
                configuredOpacity);

#if DEBUG
        LastOverlayDebugStatus = transition.ShouldCloseFailClosed
            ? (!IsCaptureExclusionVerified
                ? $"overlay: exclude-failed (err={win32Error}, aff=0x{actualAffinity:X})"
                : $"overlay: policy-blocked ({architecture})")
            : $"overlay: excluded-ok @ {Position.X},{Position.Y}";
        Debug.WriteLine(
            $"DeskMate SessionOverlayWindow.OnOpened: policyAllowed={transition.IsPolicyAllowed}, hwndPresent={hwnd != nint.Zero}, tryExcludeResult={IsCaptureExclusionVerified}, win32Error={win32Error}, affinity=0x{actualAffinity:X}, position={Position}, bounds={Bounds}, isVisible={IsVisible}, rootVisible={transition.RootIsVisible}");
#endif

        if (transition.ShouldCloseFailClosed)
        {
            OverlayTile.IsVisible = false;
            OverlayTile.Opacity = 0d;
            Hide();
            Close();
            return;
        }

        ApplyClampedCurrentPosition(persistIfChanged: true);
        _exclusionRevealReady = true;
        Opacity = transition.WindowOpacity;
        Topmost = transition.Topmost;
        OverlayTile.IsVisible = transition.RootIsVisible;
        OverlayTile.Opacity = transition.RootOpacity;
        OverlayTile.InvalidateVisual();
        InvalidateVisual();
        if (OperatingSystem.IsWindows() && hwnd != nint.Zero && transition.Topmost)
        {
            Capture.WindowsWindowPickerService.PromoteTopmostWithoutActivating(hwnd);
        }

#if DEBUG
        if (!transition.ShouldCloseFailClosed)
        {
            LastOverlayDebugStatus = $"overlay: excluded-ok @ {Position.X},{Position.Y}";
        }
#endif

        if (!OpenOverlays.Contains(this))
        {
            OpenOverlays.Add(this);
        }

        MotionPolicy.ApplyTo(this);
        SyncActiveDotPulse();
        _ = WindowMotion.AnimateEnterAsync(
            OverlayTile,
            MotionTokens.OverlayEnter,
            MotionTokens.OverlayEnterFromTransform);
    }

    /// <summary>Refreshes reduced-motion state and status dot pulse on all open overlays.</summary>
    public static void SyncReducedMotionOnOpenOverlays()
    {
        var suppress = MotionPolicy.ShouldSuppressTransitions();
        foreach (var overlay in OpenOverlays)
        {
            MotionPolicy.ApplyTo(overlay, suppress);
            overlay.SyncActiveDotPulse(suppress);
        }
    }

    private void SyncActiveDotPulse(bool? reducedMotionOverride = null)
    {
        var suppress = reducedMotionOverride ?? MotionPolicy.ShouldSuppressTransitions();
        var shouldPulse = !_isClosing && !_isClosed && !IsTemporaryPreview && !suppress;
        StatusDot.Classes.Set("active-pulse", shouldPulse);
        if (!shouldPulse)
        {
            StatusDot.Opacity = 1d;
        }
    }

    /// <summary>
    /// Plays the <c>95ms</c> reverse scale and fade before closing the overlay window.
    /// Safe against repeated calls; closes synchronously under reduced motion or headless test hosts.
    /// </summary>
    public async Task CloseWithMotionAsync()
    {
        if (_isClosed || _isClosing)
        {
            return;
        }

        _isClosing = true;
        OpenOverlays.Remove(this);
        SyncActiveDotPulse(reducedMotionOverride: true);
        OverlayContextMenu.Close();

        var effectiveDuration = MotionPolicy.ResolveDuration(MotionTokens.OverlayExit);
        if (effectiveDuration <= TimeSpan.Zero)
        {
            Close();
            return;
        }

        OverlayTile.IsHitTestVisible = false;
        try
        {
            await WindowMotion.AnimateExitAsync(
                OverlayTile,
                effectiveDuration,
                MotionTokens.OverlayExitToTransform,
                toOpacity: 0d,
                reducedMotionOverride: false);
        }
        finally
        {
            if (!_isClosed)
            {
                Close();
            }
        }
    }

    private void OnReferenceWindowClosed(object? sender, EventArgs e) => Close();

    private void OnApplicationShutdownRequested(object? sender, ShutdownRequestedEventArgs e) => Close();

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        _isClosing = true;
        _isClosed = true;
        OpenOverlays.Remove(this);
        StatusDot.Classes.Remove("active-pulse");
        WindowMotion.CancelInFlight(OverlayTile);
        if (_dragging)
        {
            _dragging = false;
            ClampAndPersistCurrentPosition();
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }

        if (_referenceWindow is not null)
        {
            _referenceWindow.Closed -= OnReferenceWindowClosed;
        }

        if (_desktopLifetime is not null)
        {
            _desktopLifetime.ShutdownRequested -= OnApplicationShutdownRequested;
        }

        if (_shellActions is not null)
        {
            _shellActions.SessionStateChanged -= OnShellSessionStateChanged;
        }

        OverlayContextMenu.Close();
        RemoveHandler(PointerReleasedEvent, OnWindowPointerReleased);
        Opened -= OnOverlayOpened;
        Closed -= OnOverlayClosed;
        SessionAppearanceChanged -= OnSessionAppearanceChanged;
    }

    private static int ToPixels(double logicalValue, double scale) => (int)Math.Round(logicalValue * scale);
}
