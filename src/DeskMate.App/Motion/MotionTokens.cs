using Avalonia.Animation.Easings;

namespace DeskMate.App.Motion;

/// <summary>
/// Centralized desktop motion timing, easing curves, and compositor transform presets.
/// Every interactive UI motion duration sits in the fast 70–160ms band; only passive
/// ambient status indicators run longer.
/// </summary>
public static class MotionTokens
{
    /// <summary>Minimum duration in the interactive desktop motion band (ms).</summary>
    public const int MinInteractiveMs = 70;

    /// <summary>Maximum duration in the interactive desktop motion band (ms).</summary>
    public const int MaxInteractiveMs = 160;

    /// <summary>Tactile press-down micro-interaction duration (70ms).</summary>
    public static readonly TimeSpan MicroPress = TimeSpan.FromMilliseconds(70);

    /// <summary>Dialog scale + opacity exit duration (95ms).</summary>
    public static readonly TimeSpan DialogExit = TimeSpan.FromMilliseconds(95);

    /// <summary>Session overlay scale + opacity exit duration (95ms).</summary>
    public static readonly TimeSpan OverlayExit = TimeSpan.FromMilliseconds(95);

    /// <summary>Fast exit duration for modal backdrop dismiss and hide-to-tray / close fades (100ms).</summary>
    public static readonly TimeSpan ExitFast = TimeSpan.FromMilliseconds(100);

    /// <summary>Hover color/border response and popup fade/settle duration (110ms).</summary>
    public static readonly TimeSpan MicroHover = TimeSpan.FromMilliseconds(110);

    /// <summary>Window minimize exit duration (110ms).</summary>
    public static readonly TimeSpan WindowExit = TimeSpan.FromMilliseconds(110);

    /// <summary>Menu, ComboBox dropdown, and ToolTip enter duration (115ms).</summary>
    public static readonly TimeSpan PopupEnter = TimeSpan.FromMilliseconds(115);

    /// <summary>Interactive card and list row hover duration (120ms).</summary>
    public static readonly TimeSpan CardHover = TimeSpan.FromMilliseconds(120);

    /// <summary>Modal backdrop dim overlay enter duration (120ms).</summary>
    public static readonly TimeSpan DimEnter = TimeSpan.FromMilliseconds(120);

    /// <summary>Settings shortcut stage cross-fade duration (120ms).</summary>
    public static readonly TimeSpan ShortcutSwitch = TimeSpan.FromMilliseconds(120);

    /// <summary>Session overlay show scale + opacity enter duration (130ms).</summary>
    public static readonly TimeSpan OverlayEnter = TimeSpan.FromMilliseconds(130);

    /// <summary>Top-level navigation single-presenter enter + settle duration (120ms).</summary>
    public static readonly TimeSpan SectionSwitch = TimeSpan.FromMilliseconds(120);

    /// <summary>Modal dialog enter duration (140ms).</summary>
    public static readonly TimeSpan DialogEnter = TimeSpan.FromMilliseconds(140);

    /// <summary>Main window open and restore duration (150ms).</summary>
    public static readonly TimeSpan WindowEnter = TimeSpan.FromMilliseconds(150);

    /// <summary>Contextual inline panel and inspector enter duration (150ms).</summary>
    public static readonly TimeSpan PanelEnter = TimeSpan.FromMilliseconds(150);

    /// <summary>In-window ToastOverlay fade duration (160ms).</summary>
    public static readonly TimeSpan ToastFade = TimeSpan.FromMilliseconds(160);

    /// <summary>Subtle passive opacity breathing cycle for active capture indicators.</summary>
    public static readonly TimeSpan ActiveDotPulse = TimeSpan.FromMilliseconds(1800);

    /// <summary>Subtle upward pixel travel used on header section switches.</summary>
    public const double SectionSwitchOffsetY = 4d;

    /// <summary>GPU-composited transform preset for main window enter/restore.</summary>
    public const string WindowEnterFromTransform = "scale(0.985) translateY(4px)";

    /// <summary>GPU-composited transform preset for main window minimize exit.</summary>
    public const string WindowMinimizeToTransform = "scale(0.975) translateY(8px)";

    /// <summary>GPU-composited transform preset for main window hide/close exit.</summary>
    public const string WindowCloseToTransform = "scale(0.98) translateY(4px)";

    /// <summary>GPU-composited transform preset for dialog enter.</summary>
    public const string DialogEnterFromTransform = "scale(0.96) translateY(6px)";

    /// <summary>GPU-composited transform preset for dialog exit.</summary>
    public const string DialogExitToTransform = "scale(0.975) translateY(4px)";

    /// <summary>GPU-composited transform preset for session overlay enter.</summary>
    public const string OverlayEnterFromTransform = "scale(0.88)";

    /// <summary>GPU-composited transform preset for session overlay exit.</summary>
    public const string OverlayExitToTransform = "scale(0.90)";

    /// <summary>GPU-composited transform preset for incoming top-level section enter.</summary>
    public const string SectionEnterFromTransform = "translateY(4px)";

    /// <summary>GPU-composited transform preset for contextual panel reveal.</summary>
    public const string PanelEnterFromTransform = "translateY(6px)";

    /// <summary>GPU-composited transform preset for popup/menu/tooltip enter.</summary>
    public const string PopupEnterFromTransform = "scale(0.97) translateY(-3px)";

    /// <summary>Identity transform string representing un-transformed resting layout.</summary>
    public const string IdentityTransform = "scale(1) translateY(0px)";

    /// <summary>Decelerated ease-out curve for entrances and user-triggered transitions.</summary>
    public static readonly Easing EnterEasing = new CubicEaseOut();

    /// <summary>Accelerated ease-in curve for exits and dismissals.</summary>
    public static readonly Easing ExitEasing = new CubicEaseIn();

    /// <summary>Gentle sinusoidal curve for passive ambient indicators.</summary>
    public static readonly Easing AmbientEasing = new SineEaseInOut();
}
