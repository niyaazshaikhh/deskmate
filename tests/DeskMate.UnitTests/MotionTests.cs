using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using DeskMate.App;
using DeskMate.App.Motion;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class MotionTests
{
    [Fact]
    public void MotionTokens_AllInteractiveDurations_StayWithinDesktop70To160MsBand()
    {
        TimeSpan[] interactiveDurations =
        [
            MotionTokens.MicroPress,
            MotionTokens.DialogExit,
            MotionTokens.OverlayExit,
            MotionTokens.ExitFast,
            MotionTokens.MicroHover,
            MotionTokens.PopupEnter,
            MotionTokens.CardHover,
            MotionTokens.DimEnter,
            MotionTokens.ShortcutSwitch,
            MotionTokens.OverlayEnter,
            MotionTokens.SectionSwitch,
            MotionTokens.DialogEnter,
            MotionTokens.PanelEnter,
            MotionTokens.ToastFade
        ];

        foreach (var duration in interactiveDurations)
        {
            Assert.InRange(duration.TotalMilliseconds, MotionTokens.MinInteractiveMs, MotionTokens.MaxInteractiveMs);
        }

        Assert.True(MotionTokens.ActiveDotPulse >= TimeSpan.FromMilliseconds(500));
        Assert.NotNull(MotionTokens.EnterEasing);
        Assert.NotNull(MotionTokens.ExitEasing);
        Assert.NotNull(MotionTokens.AmbientEasing);
    }

    [Fact]
    public void MotionPolicy_ShouldSuppressTransitions_ReturnsFalse_WhenWindowsAnimationsEnabledNonHeadless()
    {
        var suppressed = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: static () => (Succeeded: true, AnimationsEnabled: true),
            prefersReducedMotion: null,
            isHeadless: false);

        Assert.False(suppressed);
        Assert.True(MotionPolicy.AreTransitionsEnabled(suppressed));
        Assert.Equal(MotionTokens.DialogEnter, MotionPolicy.ResolveDuration(MotionTokens.DialogEnter, suppressed));
    }

    [Fact]
    public void MotionPolicy_ShouldSuppressTransitions_ReturnsTrue_WhenWindowsAnimationsDisabledOrHeadless()
    {
        var disabled = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: static () => (Succeeded: true, AnimationsEnabled: false),
            prefersReducedMotion: null,
            isHeadless: false);
        Assert.True(disabled);
        Assert.False(MotionPolicy.AreTransitionsEnabled(disabled));
        Assert.Equal(TimeSpan.Zero, MotionPolicy.ResolveDuration(MotionTokens.DialogEnter, disabled));

        var headless = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: static () => (Succeeded: true, AnimationsEnabled: true),
            prefersReducedMotion: null,
            isHeadless: true);
        Assert.True(headless);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MotionPolicy_ShouldSuppressTransitions_DefaultsToSuppressed_WhenWindowsQueryFails(bool returnedValue)
    {
        var suppressed = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: () => (Succeeded: false, AnimationsEnabled: returnedValue),
            prefersReducedMotion: null,
            isHeadless: false);

        Assert.True(suppressed);
        Assert.False(MotionPolicy.AreTransitionsEnabled(suppressed));
    }

    [Fact]
    public void MotionPolicy_ShouldSuppressTransitions_DefaultsToSuppressed_WhenQueryThrows()
    {
        var suppressed = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: static () => throw new InvalidOperationException("Simulated P/Invoke error"),
            prefersReducedMotion: null,
            isHeadless: false);

        Assert.True(suppressed);
    }

    [Fact]
    public void MotionPolicy_ShouldSuppressTransitions_HonorsExplicitReducedMotionPreference()
    {
        var suppressed = MotionPolicy.ShouldSuppressTransitions(
            isWindows: true,
            queryClientAreaAnimation: static () => (Succeeded: true, AnimationsEnabled: true),
            prefersReducedMotion: true,
            isHeadless: false);

        Assert.True(suppressed);
    }

    [Fact]
    public void MotionPolicy_ShouldSuppressTransitions_NonWindows_FailsSafeWithoutExplicitOptOut()
    {
        Assert.True(MotionPolicy.ShouldSuppressTransitions(
            isWindows: false,
            queryClientAreaAnimation: static () => (Succeeded: true, AnimationsEnabled: true),
            prefersReducedMotion: null,
            isHeadless: false));

        Assert.False(MotionPolicy.ShouldSuppressTransitions(
            isWindows: false,
            queryClientAreaAnimation: static () => (Succeeded: false, AnimationsEnabled: false),
            prefersReducedMotion: false,
            isHeadless: false));
    }

    [Fact]
    public void MotionPolicy_ApplyTo_TogglesReducedMotionClassWithoutThrowing()
    {
        var hostQuery = MotionPolicy.ShouldSuppressTransitions();
        Assert.Equal(!hostQuery, MotionPolicy.AreTransitionsEnabled(hostQuery));

        var control = new Border();
        Assert.True(MotionPolicy.ApplyTo(control, reducedMotionOverride: true));
        Assert.Contains(MotionPolicy.ReducedMotionClass, control.Classes);

        Assert.False(MotionPolicy.ApplyTo(control, reducedMotionOverride: false));
        Assert.DoesNotContain(MotionPolicy.ReducedMotionClass, control.Classes);
    }

    [Fact]
    public async Task WindowMotion_ReducedMotion_CompletesEnterAndExitAndResetsIdentity()
    {
        var visual = new Border
        {
            Opacity = 0.2,
            RenderTransform = TransformOperations.Parse(MotionTokens.DialogEnterFromTransform)
        };

        var entered = await WindowMotion.AnimateEnterAsync(
            visual,
            MotionTokens.DialogEnter,
            MotionTokens.DialogEnterFromTransform,
            reducedMotionOverride: true);

        Assert.True(entered);
        Assert.Equal(1d, visual.Opacity);
        Assert.Null(visual.RenderTransform);
        Assert.False(WindowMotion.IsExitRunning(visual));

        var exited = await WindowMotion.AnimateExitAsync(
            visual,
            MotionTokens.ExitFast,
            MotionTokens.DialogExitToTransform,
            reducedMotionOverride: true);

        Assert.True(exited);
        Assert.Equal(0d, visual.Opacity);
        Assert.NotNull(visual.RenderTransform);
        Assert.False(WindowMotion.IsExitRunning(visual));

        WindowMotion.ResetIdentity(visual);
        Assert.Equal(1d, visual.Opacity);
        Assert.Null(visual.RenderTransform);
    }

    [Fact]
    public async Task WindowMotion_SectionEnter_ReducedMotionAndCancelled_ResetsIdentityAndClearsTransitions()
    {
        var page = new Border
        {
            Opacity = 0.1,
            RenderTransform = TransformOperations.Parse(MotionTokens.SectionEnterFromTransform)
        };

        var reducedCompleted = await WindowMotion.AnimateEnterAsync(
            page,
            MotionTokens.SectionSwitch,
            MotionTokens.SectionEnterFromTransform,
            fromOpacity: 0d,
            reducedMotionOverride: true);

        Assert.True(reducedCompleted);
        Assert.Equal(1d, page.Opacity);
        Assert.Null(page.RenderTransform);
        Assert.Null(page.Transitions);

        var inFlightTask = WindowMotion.AnimateEnterAsync(
            page,
            MotionTokens.SectionSwitch,
            MotionTokens.SectionEnterFromTransform,
            fromOpacity: 0d,
            reducedMotionOverride: false);

        WindowMotion.ResetIdentity(page);
        Assert.Equal(1d, page.Opacity);
        Assert.Null(page.RenderTransform);
        Assert.Null(page.Transitions);

        var inFlightCompleted = await inFlightTask;
        Assert.False(inFlightCompleted);
    }

    [Fact]
    public void Program_Win32PlatformOptions_ExcludesFlipDiscardCompositionAndSupportsRenderOverrides()
    {
        var defaultOptions = Program.CreateWin32PlatformOptions(renderModeOverride: string.Empty);

        Assert.NotNull(defaultOptions.CompositionMode);
        Assert.DoesNotContain(Win32CompositionMode.LowLatencyDxgiSwapChain, defaultOptions.CompositionMode);
        Assert.Equal(
            [
                Win32CompositionMode.WinUIComposition,
                Win32CompositionMode.DirectComposition,
                Win32CompositionMode.RedirectionSurface
            ],
            defaultOptions.CompositionMode);
        Assert.Equal(
            [Win32RenderingMode.AngleEgl, Win32RenderingMode.Wgl, Win32RenderingMode.Software],
            defaultOptions.RenderingMode);

        var wglOptions = Program.CreateWin32PlatformOptions("wgl");
        Assert.Equal(
            [Win32RenderingMode.Wgl, Win32RenderingMode.AngleEgl, Win32RenderingMode.Software],
            wglOptions.RenderingMode);

        var softwareOptions = Program.CreateWin32PlatformOptions("SOFTWARE");
        Assert.Equal([Win32RenderingMode.Software], softwareOptions.RenderingMode);
    }

    [Fact]
    public async Task WindowMotion_ConcurrentExitAndRestoreCancellation_PreservesIdentityAndBlocksDuplicateExit()
    {
        var visual = new Border();

        var firstExitTask = WindowMotion.AnimateExitAsync(
            visual,
            TimeSpan.FromMilliseconds(120),
            MotionTokens.DialogExitToTransform,
            reducedMotionOverride: false);

        Assert.True(WindowMotion.IsExitRunning(visual));

        var duplicateExit = await WindowMotion.AnimateExitAsync(
            visual,
            TimeSpan.FromMilliseconds(120),
            MotionTokens.DialogExitToTransform,
            reducedMotionOverride: false);
        Assert.False(duplicateExit);

        // Supersede the in-flight exit with an immediate restore/reset on the creating thread.
        WindowMotion.ResetIdentity(visual);
        Assert.False(WindowMotion.IsExitRunning(visual));
        Assert.Equal(1d, visual.Opacity);
        Assert.Null(visual.RenderTransform);

        var firstExitResult = await firstExitTask;
        Assert.False(firstExitResult);
        Assert.False(WindowMotion.IsExitRunning(visual));
    }

    [Fact]
    public void NativeWindowsChrome_ApplyTaskbarChromeStyles_SetsCaptionAndMinimizeBoxWithoutSysMenu()
    {
        const uint borderOnlyBaseStyle = 0x16860000u; // WS_VISIBLE | WS_CLIPSIBLINGS | WS_CLIPCHILDREN | WS_BORDER | WS_THICKFRAME | WS_MINIMIZEBOX
        const uint exStyle = 0x00240100u;

        var (updatedStyle, updatedExStyle) = NativeWindowsChrome.ApplyTaskbarChromeStyles(borderOnlyBaseStyle, exStyle);

        Assert.Equal(exStyle, updatedExStyle);
        Assert.True((updatedStyle & 0x00C00000u) == 0x00C00000u); // WS_CAPTION intact
        Assert.True((updatedStyle & 0x00020000u) == 0x00020000u); // WS_MINIMIZEBOX intact
        Assert.True((updatedStyle & 0x00040000u) == 0x00040000u); // WS_THICKFRAME preserved
        Assert.False((updatedStyle & 0x00080000u) != 0); // WS_SYSMENU kept off so OS caption buttons never appear
    }

    [Theory]
    [InlineData("#3B414C", 0x004C413Bu)]
    [InlineData("#D7DDE7", 0x00E7DDD7u)]
    public void NativeWindowsChrome_ToColorRef_PacksThemeBorderColorsInBgrOrder(string rgb, uint colorRef)
    {
        Assert.Equal(colorRef, NativeWindowsChrome.ToColorRef(Color.Parse(rgb)));
    }
}
