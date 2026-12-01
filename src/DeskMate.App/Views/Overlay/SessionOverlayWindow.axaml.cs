using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Platform;
using Avalonia.Threading;
using DeskMate.Application;

namespace DeskMate.App.Views.Overlay;

public readonly record struct OverlayDisplayBounds(
    int WorkAreaX,
    int WorkAreaY,
    int WorkAreaWidth,
    int WorkAreaHeight,
    double Scaling);

public readonly record struct OverlayDragOutcome(
    PixelPoint FinalPosition,
    bool PersistedToStore,
    bool ShouldActivateOwner,
    bool ShouldRestoreOwnerWindow,
    bool ShouldResumePreviewAutoHide);

/// <summary>A package-free, unowned, process-local Avalonia preview of the Active-session mark.</summary>
public partial class SessionOverlayWindow : Window
{
    public const double IconSize = 64;
    private static readonly List<SessionOverlayWindow> OpenOverlays = [];
    private static PixelPoint? _lastPosition;
    private static double _sessionOpacity = 1d;

    private readonly Window? _referenceWindow;
    private readonly MockUiStateStore? _stateStore;
    private readonly IClassicDesktopStyleApplicationLifetime? _desktopLifetime;
    private bool _dragging;

    public bool IsTemporaryPreview { get; }

    public static event Action<double>? SessionOpacityChanged;
    public event EventHandler? DragStarted;
    public event EventHandler? DragCompleted;

    public static bool HasActiveSessionOverlay =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
        desktop.Windows.OfType<SessionOverlayWindow>().Any(window => !window.IsTemporaryPreview && window.IsVisible);

    public SessionOverlayWindow() : this(null)
    {
    }

    public SessionOverlayWindow(
        Window? owner,
        bool isTemporaryPreview = false,
        MockUiStateStore? stateStore = null)
    {
        _referenceWindow = owner;
        _stateStore = stateStore ?? (owner as MainWindow)?.SharedStateStore;
        _desktopLifetime = Avalonia.Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime;
        IsTemporaryPreview = isTemporaryPreview;
        InitializeComponent();
        OverlayTile.IsHitTestVisible = true;
        if (isTemporaryPreview)
        {
            AutomationProperties.SetName(
                OverlayTile,
                "DeskMate session overlay preview. Drag to reposition while previewing opacity.");
        }

        Opacity = _sessionOpacity;
        AddHandler(
            PointerReleasedEvent,
            OnWindowPointerReleased,
            RoutingStrategies.Tunnel | RoutingStrategies.Bubble,
            handledEventsToo: true);
        Opened += OnOverlayOpened;
        Closed += OnOverlayClosed;
        SessionOpacityChanged += OnSessionOpacityChanged;
        if (_referenceWindow is not null)
        {
            _referenceWindow.Closed += OnReferenceWindowClosed;
        }

        if (_desktopLifetime is not null)
        {
            _desktopLifetime.ShutdownRequested += OnApplicationShutdownRequested;
        }

        var savedPosition = ResolveSavedPosition(_stateStore);
        var screen = savedPosition is { } saved
            ? Screens.ScreenFromPoint(saved)
              ?? (_referenceWindow is null
                  ? Screens.Primary
                  : _referenceWindow.Screens.ScreenFromWindow(_referenceWindow) ?? _referenceWindow.Screens.Primary)
            : _referenceWindow is null
                ? Screens.Primary
                : _referenceWindow.Screens.ScreenFromWindow(_referenceWindow) ?? _referenceWindow.Screens.Primary;
        if (screen is null)
        {
            Position = savedPosition ?? PixelPoint.Origin;
            return;
        }

        var display = CreateDisplayBounds(screen);
        Position = CanFitOverlay(display)
            ? ResolveInitialPosition(savedPosition, display)
            : savedPosition ?? new PixelPoint(display.WorkAreaX, display.WorkAreaY);
    }

    /// <summary>Closes all open unowned overlay windows so DeskMate exits cleanly on shutdown.</summary>
    public static int CloseAllOpenOverlays()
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
            closedCount++;
            overlay.Close();
        }

        return closedCount;
    }

    public static void SetSessionOpacity(int percent)
    {
        _sessionOpacity = Math.Clamp(percent, 10, 100) / 100d;
        SessionOpacityChanged?.Invoke(_sessionOpacity);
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

    /// <summary>Clamps an overlay origin to the supplied display work area at its DPI scale.</summary>
    public static PixelPoint ClampToDisplay(PixelPoint position, OverlayDisplayBounds display)
    {
        var scale = NormalizeScale(display.Scaling);
        var sizePixels = ToPixels(IconSize, scale);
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

    /// <summary>Resolves the initial overlay position, reusing saved coordinates or defaulting below caption controls.</summary>
    public static PixelPoint ResolveInitialPosition(PixelPoint? savedPosition, OverlayDisplayBounds display)
    {
        var scale = NormalizeScale(display.Scaling);
        var sizePixels = ToPixels(IconSize, scale);
        var x = savedPosition?.X ?? display.WorkAreaX + display.WorkAreaWidth - sizePixels - ToPixels(24, scale);
        var y = savedPosition?.Y ?? display.WorkAreaY + ToPixels(88, scale);
        return ClampPosition(x, y, display.WorkAreaX, display.WorkAreaY, display.WorkAreaWidth, display.WorkAreaHeight, sizePixels, sizePixels);
    }

    public static PixelPoint ResolveInitialPosition(MockUiStateStore? stateStore, OverlayDisplayBounds display) =>
        ResolveInitialPosition(
            stateStore?.SessionOverlayPosition is { } saved ? new PixelPoint(saved.X, saved.Y) : null,
            display);

    /// <summary>Clamps a finished overlay move to the target display and persists it once in the mock store.</summary>
    public static PixelPoint CommitDraggedPosition(
        PixelPoint rawPosition,
        OverlayDisplayBounds display,
        MockUiStateStore? stateStore)
    {
        var clamped = ClampToDisplay(rawPosition, display);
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
        bool isTemporaryPreview)
    {
        var finalPosition = display is { } bounds && CanFitOverlay(bounds)
            ? ClampToDisplay(rawPosition, bounds)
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
        if (_dragging || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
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
        var outcome = EvaluateDragOutcome(Position, display, _stateStore, IsTemporaryPreview);
        if (_stateStore is null)
        {
            _lastPosition = outcome.FinalPosition;
        }

        return outcome;
    }

    private Screen? ResolveScreenForWindow() =>
        Screens.ScreenFromWindow(this)
        ?? Screens.ScreenFromPoint(Position)
        ?? (_referenceWindow is null ? null : Screens.ScreenFromWindow(_referenceWindow))
        ?? Screens.Primary;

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

    private static bool CanFitOverlay(OverlayDisplayBounds display)
    {
        var sizePixels = ToPixels(IconSize, NormalizeScale(display.Scaling));
        return display.WorkAreaWidth >= sizePixels && display.WorkAreaHeight >= sizePixels;
    }

    private static double NormalizeScale(double scaling) =>
        double.IsFinite(scaling) && scaling > 0 ? scaling : 1d;

    private void OnSessionOpacityChanged(double opacity) => Opacity = opacity;

    private void OnOverlayOpened(object? sender, EventArgs e)
    {
        if (!OpenOverlays.Contains(this))
        {
            OpenOverlays.Add(this);
        }
    }

    private void OnReferenceWindowClosed(object? sender, EventArgs e) => Close();

    private void OnApplicationShutdownRequested(object? sender, ShutdownRequestedEventArgs e) => Close();

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        OpenOverlays.Remove(this);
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

        Opened -= OnOverlayOpened;
        Closed -= OnOverlayClosed;
        SessionOpacityChanged -= OnSessionOpacityChanged;
    }

    private static int ToPixels(double logicalValue, double scale) => (int)Math.Round(logicalValue * scale);
}
