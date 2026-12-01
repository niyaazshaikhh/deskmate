using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace DeskMate.App.Motion;

/// <summary>
/// Single source of truth for OS reduced-motion evaluation, headless/test suppression,
/// duration resolution, and propagating the <c>.reduced-motion</c> class across windows and popups.
/// </summary>
public static class MotionPolicy
{
    /// <summary>Style class toggled on windows and popups when animations must be suppressed.</summary>
    public const string ReducedMotionClass = "reduced-motion";

    private const uint SpiGetClientAreaAnimation = 0x1042;
    private static readonly Lazy<bool> HeadlessAssemblyLoaded = new(() =>
        AppDomain.CurrentDomain.GetAssemblies().Any(assembly =>
            string.Equals(assembly.GetName().Name, "Avalonia.Headless", StringComparison.OrdinalIgnoreCase)));
    private static bool _popupHandlersRegistered;

    /// <summary>
    /// Returns <see langword="true"/> when UI motion should be suppressed because the OS requests
    /// reduced motion, the query fails on an unsupported host, or the app is running under a headless/test host.
    /// </summary>
    public static bool ShouldSuppressTransitions() =>
        ShouldSuppressTransitions(
            isWindows: OperatingSystem.IsWindows(),
            queryClientAreaAnimation: TryQueryWindowsClientAreaAnimation,
            prefersReducedMotion: null,
            isHeadless: IsHeadlessHost());

    /// <summary>
    /// Pure decision helper for evaluating whether UI transitions should be suppressed.
    /// </summary>
    public static bool ShouldSuppressTransitions(
        bool isWindows,
        Func<(bool Succeeded, bool AnimationsEnabled)> queryClientAreaAnimation,
        bool? prefersReducedMotion = null,
        bool isHeadless = false)
    {
        ArgumentNullException.ThrowIfNull(queryClientAreaAnimation);

        if (prefersReducedMotion == true || isHeadless)
        {
            return true;
        }

        if (!isWindows)
        {
            return prefersReducedMotion != false;
        }

        try
        {
            var (succeeded, animationsEnabled) = queryClientAreaAnimation();
            return !succeeded || !animationsEnabled;
        }
        catch
        {
            return true;
        }
    }

    /// <summary>Returns <see langword="true"/> when UI animations and transitions are permitted.</summary>
    public static bool AreTransitionsEnabled(bool suppressTransitions) => !suppressTransitions;

    /// <summary>Returns <see cref="TimeSpan.Zero"/> when reduced motion is active, otherwise <paramref name="normalDuration"/>.</summary>
    public static TimeSpan ResolveDuration(TimeSpan normalDuration) =>
        ResolveDuration(normalDuration, ShouldSuppressTransitions());

    /// <summary>Returns <see cref="TimeSpan.Zero"/> when <paramref name="reducedMotion"/> is true, otherwise <paramref name="normalDuration"/>.</summary>
    public static TimeSpan ResolveDuration(TimeSpan normalDuration, bool reducedMotion) =>
        reducedMotion || normalDuration <= TimeSpan.Zero ? TimeSpan.Zero : normalDuration;

    /// <summary>Synchronizes the <c>.reduced-motion</c> class on a target control or window.</summary>
    public static bool ApplyTo(Control target, bool? reducedMotionOverride = null)
    {
        ArgumentNullException.ThrowIfNull(target);
        var suppress = reducedMotionOverride ?? ShouldSuppressTransitions();
        target.Classes.Set(ReducedMotionClass, suppress);
        return suppress;
    }

    /// <summary>
    /// Registers process-wide handlers once so ToolTips, ComboBox dropdowns, and ContextMenus
    /// receive fast popup entrance motion or instant reduced-motion styling cleanly in PopupRoot hosts.
    /// </summary>
    public static void RegisterGlobalPopupMotion()
    {
        if (_popupHandlersRegistered)
        {
            return;
        }

        _popupHandlersRegistered = true;

        Control.LoadedEvent.AddClassHandler<ContextMenu>((menu, _) =>
        {
            ApplyTo(menu);
            WindowMotion.PrepareAndAnimatePopup(menu);
        });

        Control.LoadedEvent.AddClassHandler<ToolTip>((tooltip, _) =>
        {
            ApplyTo(tooltip);
            WindowMotion.PrepareAndAnimatePopup(tooltip);
        });

        Control.LoadedEvent.AddClassHandler<Border>((border, _) =>
        {
            if (StringComparer.Ordinal.Equals(border.Name, "PopupBorder") &&
                border.TemplatedParent is ComboBox or ContextMenu)
            {
                ApplyTo(border);
                WindowMotion.PrepareAndAnimatePopup(border);
            }
        });
    }

    /// <summary>
    /// Detects Avalonia Headless or uninitialized desktop platform hosts so tests resolve instantaneously
    /// with zero background timers or animation hangs.
    /// </summary>
    public static bool IsHeadlessHost() =>
        Avalonia.Application.Current is null || HeadlessAssemblyLoaded.Value;

    private static (bool Succeeded, bool AnimationsEnabled) TryQueryWindowsClientAreaAnimation()
    {
        if (!OperatingSystem.IsWindows())
        {
            return (false, false);
        }

        try
        {
            return SystemParametersInfoW(SpiGetClientAreaAnimation, 0, out var animationsEnabled, 0)
                ? (true, animationsEnabled != 0)
                : (false, false);
        }
        catch
        {
            return (false, false);
        }
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfoW(uint uiAction, uint uiParam, out int pvParam, uint fWinIni);
}
