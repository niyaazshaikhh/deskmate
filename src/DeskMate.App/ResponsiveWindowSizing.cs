using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace DeskMate.App;

/// <summary>Caps dialog and installer windows to the active or primary display's usable work area.</summary>
public static class ResponsiveWindowSizing
{
    public static bool FitToPrimaryWorkArea(Window window, double inset = 24)
    {
        ArgumentNullException.ThrowIfNull(window);
        return FitToScreenWorkArea(window, window.Screens.Primary, inset) is not null;
    }

    public static bool FitToActiveWorkArea(Window window, Window? referenceWindow = null, double inset = 24)
    {
        ArgumentNullException.ThrowIfNull(window);
        var screen = ResolveActiveScreen(window, referenceWindow);
        return FitToScreenWorkArea(window, screen, inset) is not null;
    }

    /// <summary>
    /// Sizes and centers an unowned standalone dialog inside the active monitor's <see cref="Screen.WorkingArea"/>
    /// using <see cref="WindowSizing.ClampPositionToWorkArea"/>.
    /// </summary>
    public static bool CenterInActiveWorkArea(Window window, Window? referenceWindow = null, double inset = 24)
    {
        ArgumentNullException.ThrowIfNull(window);
        var screen = ResolveActiveScreen(window, referenceWindow);
        if (FitToScreenWorkArea(window, screen, inset) is not { } targetScreen)
        {
            return false;
        }

        var scale = targetScreen.Scaling > 0 ? targetScreen.Scaling : 1d;
        var logicalWidth = window.Bounds.Width > 0 ? window.Bounds.Width : window.Width;
        var logicalHeight = window.Bounds.Height > 0 ? window.Bounds.Height : window.Height;
        var workArea = targetScreen.WorkingArea;
        var widthPx = (int)Math.Round(logicalWidth * scale);
        var heightPx = (int)Math.Round(logicalHeight * scale);
        var centeredX = workArea.X + (workArea.Width - widthPx) / 2;
        var centeredY = workArea.Y + (workArea.Height - heightPx) / 2;

        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.Position = WindowSizing.ClampPositionToWorkArea(
            centeredX,
            centeredY,
            logicalWidth,
            logicalHeight,
            workArea.X,
            workArea.Y,
            workArea.Width,
            workArea.Height,
            scale);
        return true;
    }

    private static Screen? FitToScreenWorkArea(Window window, Screen? screen, double inset)
    {
        if (!double.IsFinite(inset) || inset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(inset));
        }

        if (screen is null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
        {
            return null;
        }

        var scale = screen.Scaling > 0 ? screen.Scaling : 1d;
        var maximumWidth = Math.Max(320, screen.WorkingArea.Width / scale - inset);
        var maximumHeight = Math.Max(320, screen.WorkingArea.Height / scale - inset);
        window.MaxWidth = maximumWidth;
        window.MaxHeight = maximumHeight;
        window.MinWidth = Math.Min(window.MinWidth, maximumWidth);
        window.MinHeight = Math.Min(window.MinHeight, maximumHeight);
        window.Width = Math.Min(window.Width, maximumWidth);
        window.Height = Math.Min(window.Height, maximumHeight);
        return screen;
    }

    private static Screen? ResolveActiveScreen(Window window, Window? referenceWindow)
    {
        if (OperatingSystem.IsWindows() && TryGetWindowsForegroundOrCursorPoint(out var activePoint))
        {
            var activeScreen = window.Screens.ScreenFromPoint(activePoint);
            if (activeScreen is not null)
            {
                return activeScreen;
            }
        }

        return referenceWindow is not null
            ? window.Screens.ScreenFromWindow(referenceWindow) ?? window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary
            : window.Screens.ScreenFromWindow(window) ?? window.Screens.Primary;
    }

    private static bool TryGetWindowsForegroundOrCursorPoint(out PixelPoint point)
    {
        var foregroundHwnd = GetForegroundWindow();
        if (foregroundHwnd != 0 && GetWindowRect(foregroundHwnd, out var rect))
        {
            var width = rect.Right - rect.Left;
            var height = rect.Bottom - rect.Top;
            if (width > 0 && height > 0)
            {
                point = new PixelPoint(rect.Left + width / 2, rect.Top + height / 2);
                return true;
            }
        }

        if (GetCursorPos(out var cursor))
        {
            point = new PixelPoint(cursor.X, cursor.Y);
            return true;
        }

        point = default;
        return false;
    }

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern nint GetForegroundWindow();

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(nint hWnd, out NativeRect lpRect);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint lpPoint);

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }
}
