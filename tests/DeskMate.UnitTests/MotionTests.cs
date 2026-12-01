using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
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
            MotionTokens.WindowExit,
            MotionTokens.PopupEnter,
            MotionTokens.CardHover,
            MotionTokens.DimEnter,
            MotionTokens.ShortcutSwitch,
            MotionTokens.OverlayEnter,
            MotionTokens.SectionSwitch,
            MotionTokens.DialogEnter,
            MotionTokens.WindowEnter,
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
        Assert.Equal(MotionTokens.WindowEnter, MotionPolicy.ResolveDuration(MotionTokens.WindowEnter, suppressed));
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
        Assert.Equal(TimeSpan.Zero, MotionPolicy.ResolveDuration(MotionTokens.WindowEnter, disabled));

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
            RenderTransform = TransformOperations.Parse(MotionTokens.WindowEnterFromTransform)
        };

        var entered = await WindowMotion.AnimateEnterAsync(
            visual,
            MotionTokens.WindowEnter,
            MotionTokens.WindowEnterFromTransform,
            reducedMotionOverride: true);

        Assert.True(entered);
        Assert.Equal(1d, visual.Opacity);
        Assert.Null(visual.RenderTransform);
        Assert.False(WindowMotion.IsExitRunning(visual));

        var exited = await WindowMotion.AnimateExitAsync(
            visual,
            MotionTokens.ExitFast,
            MotionTokens.WindowCloseToTransform,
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
    public async Task SubtleSectionTransition_ReducedMotionAndCancelled_CompletesCleanlyAtIdentity()
    {
        var transition = new SubtleSectionTransition(static () => true);
        Assert.Equal(MotionTokens.SectionSwitch, transition.Duration);
        Assert.Equal(MotionTokens.SectionSwitchOffsetY, transition.VerticalOffset);

        var from = new Border { Opacity = 0.5, IsVisible = true };
        var to = new Border
        {
            Opacity = 0.1,
            IsVisible = true,
            RenderTransform = TransformOperations.Parse("translateY(4px)")
        };

        await transition.Start(from, to, forward: true, CancellationToken.None);

        Assert.Equal(1d, to.Opacity);
        Assert.Null(to.RenderTransform);
        Assert.True(to.IsVisible);
        Assert.Null(from.RenderTransform);

        var normalTransition = new SubtleSectionTransition(static () => false);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        to.Opacity = 0.2;
        await normalTransition.Start(from, to, forward: true, cts.Token);
        Assert.Equal(1d, to.Opacity);
        Assert.Null(to.RenderTransform);
    }

    [Fact]
    public async Task WindowMotion_ConcurrentExitAndRestoreCancellation_PreservesIdentityAndBlocksDuplicateExit()
    {
        var visual = new Border();

        var firstExitTask = WindowMotion.AnimateExitAsync(
            visual,
            TimeSpan.FromMilliseconds(120),
            MotionTokens.WindowCloseToTransform,
            reducedMotionOverride: false);

        Assert.True(WindowMotion.IsExitRunning(visual));

        var duplicateExit = await WindowMotion.AnimateExitAsync(
            visual,
            TimeSpan.FromMilliseconds(120),
            MotionTokens.WindowCloseToTransform,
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
}
