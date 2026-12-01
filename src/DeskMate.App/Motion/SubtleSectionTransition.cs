using Avalonia;
using Avalonia.Animation;
using Avalonia.Media.Transformation;
using Avalonia.Threading;

namespace DeskMate.App.Motion;

/// <summary>
/// Fast, GPU-composited <see cref="IPageTransition"/> for top-level section switches
/// (<c>140ms</c> cross-fade + subtle <c>4px</c> vertical settle), honoring OS reduced-motion
/// and rapid-navigation cancellation cleanly.
/// </summary>
public sealed class SubtleSectionTransition : IPageTransition
{
    private readonly Func<bool> _isReducedMotion;

    public SubtleSectionTransition()
        : this(MotionPolicy.ShouldSuppressTransitions)
    {
    }

    public SubtleSectionTransition(Func<bool> isReducedMotion)
    {
        _isReducedMotion = isReducedMotion ?? throw new ArgumentNullException(nameof(isReducedMotion));
    }

    public TimeSpan Duration { get; init; } = MotionTokens.SectionSwitch;

    public double VerticalOffset { get; init; } = MotionTokens.SectionSwitchOffsetY;

    public async Task Start(Visual? from, Visual? to, bool forward, CancellationToken cancellationToken)
    {
        if (cancellationToken.IsCancellationRequested)
        {
            ResetVisual(to, visible: true);
            ResetVisual(from, visible: false);
            return;
        }

        var effectiveDuration = MotionPolicy.ResolveDuration(Duration, _isReducedMotion());
        if (effectiveDuration <= TimeSpan.Zero || (from is null && to is null))
        {
            ResetVisual(from, visible: false);
            ResetVisual(to, visible: true);
            return;
        }

        var origin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        var fromStartTransform = TransformOperations.Identity;
        var toStartTransform = TransformOperations.Parse($"translateY({VerticalOffset:0.##}px)");
        var exitDuration = TimeSpan.FromMilliseconds(Math.Max(MotionTokens.MinInteractiveMs, Math.Round(effectiveDuration.TotalMilliseconds * 0.7)));

        if (from is not null)
        {
            ClearTransitions(from);
            from.RenderTransformOrigin = origin;
            from.Opacity = 1d;
            from.RenderTransform = fromStartTransform;
        }

        if (to is not null)
        {
            ClearTransitions(to);
            to.RenderTransformOrigin = origin;
            to.IsVisible = true;
            to.Opacity = 0d;
            to.RenderTransform = toStartTransform;
        }

        void StartCompositorTransitions()
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            if (from is Animatable fromAnimatable)
            {
                fromAnimatable.Transitions = new Transitions
                {
                    new DoubleTransition
                    {
                        Property = Visual.OpacityProperty,
                        Duration = exitDuration,
                        Easing = MotionTokens.ExitEasing
                    }
                };
                from.Opacity = 0d;
            }

            if (to is Animatable toAnimatable)
            {
                toAnimatable.Transitions = new Transitions
                {
                    new DoubleTransition
                    {
                        Property = Visual.OpacityProperty,
                        Duration = effectiveDuration,
                        Easing = MotionTokens.EnterEasing
                    },
                    new TransformOperationsTransition
                    {
                        Property = Visual.RenderTransformProperty,
                        Duration = effectiveDuration,
                        Easing = MotionTokens.EnterEasing
                    }
                };
                to.Opacity = 1d;
                to.RenderTransform = TransformOperations.Identity;
            }
        }

        using var cancellationRegistration = cancellationToken.Register(() =>
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                ResetVisual(from, visible: false);
                ResetVisual(to, visible: true);
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    ResetVisual(from, visible: false);
                    ResetVisual(to, visible: true);
                }, DispatcherPriority.Send);
            }
        });

        Dispatcher.UIThread.Post(StartCompositorTransitions, DispatcherPriority.Render);

        try
        {
            await Task.Delay(effectiveDuration, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        ResetVisual(from, visible: false);
        ResetVisual(to, visible: true);
    }

    private static void ClearTransitions(Visual? visual)
    {
        if (visual is Animatable animatable)
        {
            animatable.Transitions = null;
        }
    }

    private static void ResetVisual(Visual? visual, bool visible)
    {
        if (visual is null)
        {
            return;
        }

        ClearTransitions(visual);
        visual.Opacity = 1d;
        visual.RenderTransform = null;
        if (visible)
        {
            visual.IsVisible = true;
        }
    }
}
