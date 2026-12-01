using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Input;
using Avalonia.Platform;
using Avalonia.Interactivity;

namespace DeskMate.App.Views.Overlay;

/// <summary>A package-free, process-local Avalonia preview of the Active-session mark.</summary>
public partial class SessionOverlayWindow : Window
{
    public const double IconSize = 64;
    private static PixelPoint? _lastPosition;
    private static double _sessionOpacity = 1d;

    private readonly Window? _owner;
    private bool _dragging;
    private Point _lastPointerPosition;
    private double _scale = 1d;

    public bool IsTemporaryPreview { get; }

    public static event Action<double>? SessionOpacityChanged;

    public static bool HasActiveSessionOverlay =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop &&
        desktop.Windows.OfType<SessionOverlayWindow>().Any(window => !window.IsTemporaryPreview && window.IsVisible);

    public SessionOverlayWindow() : this(null)
    {
    }

    public SessionOverlayWindow(Window? owner, bool isTemporaryPreview = false)
    {
        _owner = owner;
        IsTemporaryPreview = isTemporaryPreview;
        InitializeComponent();
        OverlayTile.IsHitTestVisible = !isTemporaryPreview;
        if (isTemporaryPreview)
        {
            AutomationProperties.SetName(
                OverlayTile,
                "DeskMate session overlay preview. Temporary preview while adjusting opacity.");
        }

        Opacity = _sessionOpacity;
        Closed += OnOverlayClosed;
        SessionOpacityChanged += OnSessionOpacityChanged;

        var screen = owner is null
            ? Screens.Primary
            : owner.Screens.ScreenFromWindow(owner) ?? owner.Screens.Primary;
        if (screen is null)
        {
            Position = PixelPoint.Origin;
            return;
        }

        _scale = screen.Scaling > 0 ? screen.Scaling : 1d;
        var workArea = screen.WorkingArea;
        var sizePixels = ToPixels(IconSize, _scale);
        var x = _lastPosition?.X ?? workArea.X + workArea.Width - sizePixels - ToPixels(24, _scale);
        var y = _lastPosition?.Y ?? workArea.Y + ToPixels(88, _scale);
        Position = ClampPosition(x, y, workArea.X, workArea.Y, workArea.Width, workArea.Height, sizePixels, sizePixels);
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

    private void OnPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _dragging = true;
        _lastPointerPosition = e.GetPosition(this);
        e.Pointer.Capture(OverlayTile);
        e.Handled = true;
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        var pointerPosition = e.GetPosition(this);
        var deltaX = (int)Math.Round((pointerPosition.X - _lastPointerPosition.X) * _scale);
        var deltaY = (int)Math.Round((pointerPosition.Y - _lastPointerPosition.Y) * _scale);
        _lastPointerPosition = pointerPosition;

        var screen = Screens.ScreenFromPoint(Position) ??
                     (_owner is null ? null : Screens.ScreenFromWindow(_owner)) ??
                     Screens.Primary;
        if (screen is null)
        {
            return;
        }

        _scale = screen.Scaling > 0 ? screen.Scaling : 1d;
        var sizePixels = ToPixels(IconSize, _scale);
        var workArea = screen.WorkingArea;
        Position = ClampPosition(
            Position.X + deltaX,
            Position.Y + deltaY,
            workArea.X,
            workArea.Y,
            workArea.Width,
            workArea.Height,
            sizePixels,
            sizePixels);
        _lastPosition = Position;
        e.Handled = true;
    }

    private void OnPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        if (!_dragging)
        {
            return;
        }

        _dragging = false;
        e.Pointer.Capture(null);
        _lastPosition = Position;
        e.Handled = true;
    }

    private void OnSessionOpacityChanged(double opacity) => Opacity = opacity;

    private void OnOverlayClosed(object? sender, EventArgs e)
    {
        if (!IsTemporaryPreview)
        {
            _lastPosition = Position;
        }

        SessionOpacityChanged -= OnSessionOpacityChanged;
    }

    private static int ToPixels(double logicalValue, double scale) => (int)Math.Round(logicalValue * scale);
}
