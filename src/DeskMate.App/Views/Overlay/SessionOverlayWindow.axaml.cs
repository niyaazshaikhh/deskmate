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

/// <summary>A package-free, process-local Avalonia preview of the Active-session mark.</summary>
public partial class SessionOverlayWindow : Window
{
    public const double IconSize = 64;
    private static PixelPoint? _lastPosition;
    private static double _sessionOpacity = 1d;

    private readonly Window? _owner;
    private readonly MockUiStateStore? _stateStore;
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
        _owner = owner;
        _stateStore = stateStore ?? (owner as MainWindow)?.SharedStateStore;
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
        Closed += OnOverlayClosed;
        SessionOpacityChanged += OnSessionOpacityChanged;

        var savedPosition = ResolveSavedPosition(_stateStore);
        var screen = savedPosition is { } saved
            ? Screens.ScreenFromPoint(saved)
              ?? (owner is null ? Screens.Primary : owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary)
            : owner is null
                ? Screens.Primary
                : owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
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
        var finalPosition = ClampAndPersistCurrentPosition();
        if (Position != finalPosition)
        {
            Position = finalPosition;
        }

        if (IsTemporaryPreview && IsActive && _owner is { IsVisible: true, WindowState: not WindowState.Minimized })
        {
            _owner.Activate();
        }

        DragCompleted?.Invoke(this, EventArgs.Empty);
    }

    private PixelPoint ClampAndPersistCurrentPosition()
    {
        var screen = ResolveScreenForWindow();
        var finalPosition = Position;
        if (screen is not null)
        {
            var display = CreateDisplayBounds(screen);
            if (CanFitOverlay(display))
            {
                finalPosition = ClampToDisplay(Position, display);
            }
        }

        if (_stateStore is not null)
        {
            _stateStore.SetSessionOverlayPosition(finalPosition.X, finalPosition.Y);
        }
        else
        {
            _lastPosition = finalPosition;
        }

        return finalPosition;
    }

    private Screen? ResolveScreenForWindow() =>
        Screens.ScreenFromWindow(this)
        ?? Screens.ScreenFromPoint(Position)
        ?? (_owner is null ? null : Screens.ScreenFromWindow(_owner))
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

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (_dragging)
        {
            _dragging = false;
            ClampAndPersistCurrentPosition();
            DragCompleted?.Invoke(this, EventArgs.Empty);
        }

        SessionOpacityChanged -= OnSessionOpacityChanged;
    }

    private static int ToPixels(double logicalValue, double scale) => (int)Math.Round(logicalValue * scale);
}
