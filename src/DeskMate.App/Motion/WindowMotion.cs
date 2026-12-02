using System.Runtime.CompilerServices;
using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Media.Transformation;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace DeskMate.App.Motion;

/// <summary>
/// Centralized GPU-composited animator (<see cref="Visual.OpacityProperty"/> + <see cref="TransformOperations"/>)
/// with per-target cancellation and re-entrancy guards across windows, dialogs, overlays, panels, and popups.
/// Never touches layout metrics (<c>Width</c>, <c>Height</c>, <c>Margin</c>) and uses no legacy WPF transforms.
/// </summary>
public static class WindowMotion
{
    private sealed class TargetState
    {
        public CancellationTokenSource? ActiveCts;
        public bool IsExitInProgress;
        public long Generation;
    }

    private static readonly ConditionalWeakTable<Visual, TargetState> States = new();

    /// <summary>Resets a surface immediately to full opacity with no active motion transforms.</summary>
    public static void ResetIdentity(Visual target)
    {
        ArgumentNullException.ThrowIfNull(target);
        CancelInFlight(target);
        ApplyIdentityImmediate(target);
    }

    /// <summary>Cancels any running enter/exit animation on <paramref name="target"/> and restores resting identity.</summary>
    public static void CancelInFlight(Visual target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (!States.TryGetValue(target, out var state))
        {
            return;
        }

        state.Generation++;
        state.IsExitInProgress = false;
        if (state.ActiveCts is { } cts)
        {
            state.ActiveCts = null;
            cts.Cancel();
        }
    }

    /// <summary>Returns whether a window-level exit transition is currently running for <paramref name="target"/>.</summary>
    public static bool IsExitRunning(Visual target)
    {
        ArgumentNullException.ThrowIfNull(target);
        return States.TryGetValue(target, out var state) && state.IsExitInProgress;
    }

    /// <summary>
    /// Plays an enter transition from <paramref name="fromTransform"/> + <paramref name="fromOpacity"/>
    /// to resting identity (<c>Opacity = 1</c>, <c>RenderTransform = null</c>).
    /// Resolves synchronously with identity state when reduced motion is enabled.
    /// </summary>
    public static Task<bool> AnimateEnterAsync(
        Visual target,
        TimeSpan duration,
        string fromTransform,
        double fromOpacity = 0d,
        bool? reducedMotionOverride = null,
        Action<Visual>? onRestoreVisual = null) =>
        RunTransitionAsync(
            target,
            isExit: false,
            duration,
            fromOpacity,
            toOpacity: 1d,
            fromTransform,
            toTransform: MotionTokens.IdentityTransform,
            MotionTokens.EnterEasing,
            resetIdentityAtEnd: true,
            reducedMotionOverride,
            onRestoreVisual);

    /// <summary>
    /// Plays an exit transition from resting identity to <paramref name="toTransform"/> + <paramref name="toOpacity"/>.
    /// Re-entrant calls while an exit is already running return <see langword="false"/> safely.
    /// </summary>
    public static Task<bool> AnimateExitAsync(
        Visual target,
        TimeSpan duration,
        string toTransform,
        double toOpacity = 0d,
        bool? reducedMotionOverride = null,
        Action<Visual>? onRestoreVisual = null) =>
        RunTransitionAsync(
            target,
            isExit: true,
            duration,
            fromOpacity: target.Opacity > 0d ? target.Opacity : 1d,
            toOpacity,
            fromTransform: MotionTokens.IdentityTransform,
            toTransform,
            MotionTokens.ExitEasing,
            resetIdentityAtEnd: false,
            reducedMotionOverride,
            onRestoreVisual);

    /// <summary>Plays a fast contextual panel entrance (<c>150ms</c> fade + <c>translateY(6px -&gt; 0)</c>).</summary>
    public static void AnimatePanelEnter(
        Visual? target,
        TimeSpan? duration = null,
        string? fromTransform = null,
        bool? reducedMotionOverride = null)
    {
        if (target is null)
        {
            return;
        }

        _ = AnimateEnterAsync(
            target,
            duration ?? MotionTokens.PanelEnter,
            fromTransform ?? MotionTokens.PanelEnterFromTransform,
            fromOpacity: 0d,
            reducedMotionOverride);
    }

    /// <summary>Plays a fast enter transition (<c>115ms</c> fade + settle) on an opened popup surface.</summary>
    internal static void PrepareAndAnimatePopup(Control popupControl)
    {
        var visualTarget = ResolvePopupVisual(popupControl);
        if (visualTarget is null)
        {
            return;
        }

        if (MotionPolicy.ShouldSuppressTransitions())
        {
            ResetIdentity(visualTarget);
            return;
        }

        _ = AnimateEnterAsync(
            visualTarget,
            MotionTokens.PopupEnter,
            MotionTokens.PopupEnterFromTransform,
            fromOpacity: 0d);
    }

    /// <summary>
    /// Animates a modal dialog close and preserves any <typeparamref name="TResult"/> passed to <see cref="Window.Close(object?)"/>
    /// by waiting for exit motion BEFORE committing the underlying Win32/Avalonia window close.
    /// </summary>
    public static async Task CloseDialogWithResultAsync<TResult>(
        Window dialog,
        TResult result,
        Action allowNextClose,
        Action? onBeginExit = null,
        bool? reducedMotionOverride = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(allowNextClose);

        var target = dialog.Content as Visual ?? dialog;
        if (IsExitRunning(target))
        {
            return;
        }

        var effectiveDuration = MotionPolicy.ResolveDuration(
            MotionTokens.DialogExit,
            reducedMotionOverride ?? MotionPolicy.ShouldSuppressTransitions());
        if (effectiveDuration <= TimeSpan.Zero)
        {
            allowNextClose();
            CommitDialogClose(dialog, result);
            return;
        }

        dialog.IsHitTestVisible = false;
        onBeginExit?.Invoke();
        try
        {
            await AnimateExitAsync(
                target,
                effectiveDuration,
                MotionTokens.DialogExitToTransform,
                toOpacity: 0d,
                reducedMotionOverride: false);
        }
        finally
        {
            allowNextClose();
            CommitDialogClose(dialog, result);
        }
    }

    /// <summary>
    /// Displays an unowned dialog standalone above third-party windows (topmost, hidden from taskbar,
    /// centered inside the active monitor's working area) and resolves when closed via <paramref name="getResult"/>.
    /// </summary>
    public static Task<TResult?> ShowStandaloneDialogAsync<TResult>(
        Window dialog,
        Func<TResult?> getResult,
        Window? referenceWindow = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(getResult);

        var tcs = new TaskCompletionSource<TResult?>(TaskCreationOptions.RunContinuationsAsynchronously);
        dialog.Topmost = true;
        dialog.ShowInTaskbar = false;
        ResponsiveWindowSizing.CenterInActiveWorkArea(dialog, referenceWindow);

        EventHandler? closedHandler = null;
        closedHandler = (_, _) =>
        {
            dialog.Closed -= closedHandler;
            tcs.TrySetResult(getResult());
        };
        dialog.Closed += closedHandler;

        dialog.Show();
        dialog.Activate();
        return tcs.Task;
    }

    private static void CommitDialogClose<TResult>(Window dialog, TResult result)
    {
        if (dialog.Owner is null)
        {
            dialog.Close();
        }
        else
        {
            dialog.Close(result);
        }
    }

    /// <summary>
    /// Animates a non-result dialog close (or void <see cref="Window.Close()"/>) cleanly.
    /// </summary>
    public static async Task CloseDialogAsync(
        Window dialog,
        Action allowNextClose,
        Action? onBeginExit = null,
        bool? reducedMotionOverride = null)
    {
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(allowNextClose);

        var target = dialog.Content as Visual ?? dialog;
        if (IsExitRunning(target))
        {
            return;
        }

        var effectiveDuration = MotionPolicy.ResolveDuration(
            MotionTokens.DialogExit,
            reducedMotionOverride ?? MotionPolicy.ShouldSuppressTransitions());
        if (effectiveDuration <= TimeSpan.Zero)
        {
            allowNextClose();
            dialog.Close();
            return;
        }

        dialog.IsHitTestVisible = false;
        onBeginExit?.Invoke();
        try
        {
            await AnimateExitAsync(
                target,
                effectiveDuration,
                MotionTokens.DialogExitToTransform,
                toOpacity: 0d,
                reducedMotionOverride: false);
        }
        finally
        {
            allowNextClose();
            dialog.Close();
        }
    }

    private static Visual? ResolvePopupVisual(Control popupControl) =>
        popupControl is ContextMenu
            ? popupControl.GetVisualDescendants()
                .OfType<Border>()
                .FirstOrDefault(border => StringComparer.Ordinal.Equals(border.Name, "PopupBorder"))
              ?? popupControl
            : popupControl;

    private static async Task<bool> RunTransitionAsync(
        Visual target,
        bool isExit,
        TimeSpan duration,
        double fromOpacity,
        double toOpacity,
        string fromTransform,
        string toTransform,
        Easing easing,
        bool resetIdentityAtEnd,
        bool? reducedMotionOverride,
        Action<Visual>? onRestoreVisual)
    {
        ArgumentNullException.ThrowIfNull(target);
        var state = States.GetOrCreateValue(target);

        if (isExit && state.IsExitInProgress)
        {
            return false;
        }

        var effectiveDuration = MotionPolicy.ResolveDuration(
            duration,
            reducedMotionOverride ?? MotionPolicy.ShouldSuppressTransitions());

        var previousCts = state.ActiveCts;
        state.ActiveCts = null;
        previousCts?.Cancel();

        var generation = ++state.Generation;

        if (effectiveDuration <= TimeSpan.Zero)
        {
            state.IsExitInProgress = false;
            ClearTransitionsImmediate(target);
            if (resetIdentityAtEnd)
            {
                ApplyIdentityImmediate(target);
                onRestoreVisual?.Invoke(target);
            }
            else
            {
                target.Opacity = toOpacity;
                target.RenderTransform = ParseTransformOrNull(toTransform);
            }

            return true;
        }

        var cts = new CancellationTokenSource();
        state.ActiveCts = cts;
        state.IsExitInProgress = isExit;

        var origin = new RelativePoint(0.5, 0.5, RelativeUnit.Relative);
        ClearTransitionsImmediate(target);
        target.RenderTransformOrigin = origin;
        target.Opacity = fromOpacity;
        target.RenderTransform = ParseTransformOrNull(fromTransform) ?? TransformOperations.Identity;

        void ApplyTargetValues()
        {
            if (cts.IsCancellationRequested || state.Generation != generation)
            {
                return;
            }

            target.Transitions = new Transitions
            {
                new DoubleTransition
                {
                    Property = Visual.OpacityProperty,
                    Duration = effectiveDuration,
                    Easing = easing
                },
                new TransformOperationsTransition
                {
                    Property = Visual.RenderTransformProperty,
                    Duration = effectiveDuration,
                    Easing = easing
                }
            };
            target.Opacity = toOpacity;
            target.RenderTransform = ParseTransformOrNull(toTransform) ?? TransformOperations.Identity;
        }

        void OnDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e) =>
            cts.Cancel();

        target.DetachedFromVisualTree += OnDetachedFromVisualTree;
        Dispatcher.UIThread.Post(ApplyTargetValues, DispatcherPriority.Render);

        // Give the Render-priority frame one vsync margin (~16ms) after starting so the compositor
        // transition finishes cleanly before Transitions and RenderTransform are reset to identity.
        var waitDuration = effectiveDuration + TimeSpan.FromMilliseconds(16);

        try
        {
            await Task.Delay(waitDuration, cts.Token);
        }
        catch (OperationCanceledException)
        {
            if (state.Generation == generation)
            {
                state.IsExitInProgress = false;
                DispatchIdentityReset(target, onRestoreVisual);
            }

            return false;
        }
        finally
        {
            target.DetachedFromVisualTree -= OnDetachedFromVisualTree;
            if (ReferenceEquals(state.ActiveCts, cts))
            {
                state.ActiveCts = null;
            }

            cts.Dispose();
        }

        if (state.Generation != generation)
        {
            return false;
        }

        state.IsExitInProgress = false;
        if (resetIdentityAtEnd)
        {
            DispatchIdentityReset(target, onRestoreVisual);
        }
        else if (Dispatcher.UIThread.CheckAccess())
        {
            ClearTransitionsImmediate(target);
        }
        else
        {
            Dispatcher.UIThread.Post(() => ClearTransitionsImmediate(target), DispatcherPriority.Send);
        }

        return true;
    }

    private static void DispatchIdentityReset(Visual target, Action<Visual>? onRestoreVisual)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplyIdentityImmediate(target);
            onRestoreVisual?.Invoke(target);
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            ApplyIdentityImmediate(target);
            onRestoreVisual?.Invoke(target);
        }, DispatcherPriority.Send);
    }

    private static void ClearTransitionsImmediate(Visual target)
    {
        if (target is Animatable animatable)
        {
            animatable.Transitions = null;
        }
    }

    private static void ApplyIdentityImmediate(Visual target)
    {
        ClearTransitionsImmediate(target);
        target.Opacity = 1d;
        target.RenderTransform = null;
        target.RenderTransformOrigin = RelativePoint.Center;
    }

    private static TransformOperations? ParseTransformOrNull(string? transform) =>
        string.IsNullOrWhiteSpace(transform)
            ? null
            : TransformOperations.Parse(transform);
}
