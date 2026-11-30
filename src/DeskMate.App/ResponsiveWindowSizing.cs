using Avalonia.Controls;

namespace DeskMate.App;

/// <summary>Caps dialog and installer windows to the primary display's usable work area.</summary>
public static class ResponsiveWindowSizing
{
    public static bool FitToPrimaryWorkArea(Window window, double inset = 24)
    {
        ArgumentNullException.ThrowIfNull(window);
        if (!double.IsFinite(inset) || inset < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(inset));
        }

        var screen = window.Screens.Primary;
        if (screen is null || screen.WorkingArea.Width <= 0 || screen.WorkingArea.Height <= 0)
        {
            return false;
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
        return true;
    }
}
