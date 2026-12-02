using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Styling;

namespace DeskMate.App;

public static class NativeWindowsChrome
{
    private const uint WsMinimizeBox = 0x00020000;
    private const uint WsSysMenu = 0x00080000;
    private const uint WsCaption = 0x00C00000;
    private const uint DwmwaUseImmersiveDarkMode = 20;
    private const uint DwmwaWindowCornerPreference = 33;
    private const uint DwmwaBorderColor = 34;
    private const uint DwmwcpRound = 2;
    private const uint DwmwaColorDefault = 0xFFFFFFFF;
    private const uint WmNcCalcSize = 0x0083;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoZOrder = 0x0004;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;

    internal static void Configure(Window window)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        Win32Properties.AddWindowStylesCallback(window, ApplyTaskbarChromeStyles);
        if (OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            Win32Properties.AddWndProcHookCallback(window, FitClientToFrame);
        }
    }

    internal static void PrepareInitialClientSize(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) || GetHwnd(window) is not { } hwnd)
        {
            return;
        }

        // Size the hidden HWND before Avalonia can add its usual non-client sizing allowance.
        var scale = GetDpiForWindow(hwnd) / 96d;
        _ = SetWindowPos(hwnd, 0, 0, 0, (int)(window.Width * scale), (int)(window.Height * scale),
            SwpNoMove | SwpNoZOrder | SwpNoActivate | SwpFrameChanged);
    }

    internal static void ApplyDwmAttributes(Window window)
    {
        if (!OperatingSystem.IsWindows() || GetHwnd(window) is not { } hwnd)
        {
            return;
        }

        var theme = window.ActualThemeVariant;
        var darkMode = theme == ThemeVariant.Dark ? 1u : 0u;
        var corners = DwmwcpRound;
        var borderColor = window.TryFindResource("BorderBrush", theme, out var resource) &&
                          resource is ISolidColorBrush brush
            ? ToColorRef(brush.Color)
            : DwmwaColorDefault;

        // Older Windows versions may reject individual attributes. Their HRESULTs are advisory.
        _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, in darkMode, sizeof(uint));
        _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, in corners, sizeof(uint));
        _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, in borderColor, sizeof(uint));
    }

    // Preserve native taskbar animations and keep caption buttons in the Avalonia header.
    public static (uint style, uint exStyle) ApplyTaskbarChromeStyles(uint style, uint exStyle) =>
        ((style | WsCaption | WsMinimizeBox) & ~WsSysMenu, exStyle);

    public static uint ToColorRef(Color color) =>
        ((uint)color.B << 16) | ((uint)color.G << 8) | color.R;

    private static nint? GetHwnd(Window window) =>
        window.TryGetPlatformHandle() is { HandleDescriptor: "HWND", Handle: var hwnd } && hwnd != 0
            ? hwnd
            : null;

    private static nint FitClientToFrame(nint hwnd, uint message, nint wParam, nint lParam, ref bool handled)
    {
        // Avalonia's captioned extended client otherwise leaves a translucent native resize gutter.
        // Windows still handles resize hit testing and clips the opaque client to the rounded frame.
        handled = message == WmNcCalcSize && wParam != 0 && !IsIconic(hwnd) && !IsZoomed(hwnd);
        return 0;
    }

    [DllImport("dwmapi.dll", ExactSpelling = true)]
    private static extern int DwmSetWindowAttribute(nint hwnd, uint attribute, in uint value, int size);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern uint GetDpiForWindow(nint hwnd);

    [DllImport("user32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        nint hwnd, nint insertAfter, int x, int y, int width, int height, uint flags);
}
