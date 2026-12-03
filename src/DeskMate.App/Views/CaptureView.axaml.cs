using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using DeskMate.App.Motion;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public readonly record struct CaptureStatusInfo(string Label, bool IsActive);

public readonly record struct CaptureSelectionPresentation(
    string WindowActionLabel,
    string FullScreenActionLabel,
    string WindowAccessibleName,
    string FullScreenAccessibleName,
    string WindowTooltip,
    string FullScreenTooltip);

/// <summary>
/// Pure view-model logic for CaptureView selection labels, tooltips, accessible descriptions, and mock session status.
/// Keeps UI behavior and shared-store assertions unit-testable without live OS capture hooks.
/// </summary>
public static class CaptureViewLogic
{
    public static CaptureStatusInfo ResolveStatus(
        bool isMockSessionActive,
        bool isLocallyCapturing = false,
        string? streamingProvider = null,
        bool isDebugBuild = true) =>
        isLocallyCapturing
            ? new CaptureStatusInfo(streamingProvider is null
                ? "Capture active (local)"
                : $"Capture active · Streaming to {streamingProvider}", IsActive: true)
            : isMockSessionActive
            ? new CaptureStatusInfo(isDebugBuild ? "Capture active (preview)" : "Capture active", IsActive: true)
            : new CaptureStatusInfo("Capture is off", IsActive: false);

    public static CaptureSelectionPresentation ResolveSelection(CaptureSource selectedSource)
    {
        var windowSelected = selectedSource == CaptureSource.Window;
        return new CaptureSelectionPresentation(
            WindowActionLabel: windowSelected ? "Default" : "Set as default",
            FullScreenActionLabel: windowSelected ? "Set as default" : "Default",
            WindowAccessibleName: windowSelected
                ? "Capture a Window, selected as the default source"
                : "Set Capture a Window as the default source",
            FullScreenAccessibleName: windowSelected
                ? "Set Capture full Screen as the default source"
                : "Capture full Screen, selected as the default source",
            WindowTooltip: windowSelected
                ? "Capture a Window is your current default"
                : "Set Capture a Window as the default mode",
            FullScreenTooltip: windowSelected
                ? "Set Capture full Screen as the default mode"
                : "Capture full Screen is your current default");
    }
}

public partial class CaptureView : UserControl
{
    private MockUiStateStore _state = null!;
    private MainWindow? _ownerWindow;
    private DesktopShellActionHandler? _subscribedShellActions;
    private bool _suppressMotion;
    private bool _isShellForegroundActive = true;
    private bool _isUpdatingFocusCheckBox;
    private IScreenCaptureService? _screenCapture;
    private bool _usesLiveCapture;
    private Func<string?>? _streamingProvider;
    private Func<bool?>? _liveMicrophoneEnabled;
#if DEBUG
    private readonly DispatcherTimer _frameReadout = new() { Interval = TimeSpan.FromSeconds(1) };
#endif

    public CaptureView()
    {
        InitializeComponent();
        _suppressMotion = MotionPolicy.ShouldSuppressTransitions();
        DetachedFromVisualTree += (_, _) =>
        {
#if DEBUG
            _frameReadout.Stop();
            _frameReadout.Tick -= OnFrameReadoutTick;
#endif
            if (_state is not null)
            {
                _state.SettingsChanged -= OnSharedSettingsChanged;
            }

            if (_subscribedShellActions is not null)
            {
                _subscribedShellActions.SessionStateChanged -= OnShellSessionStateChanged;
                _subscribedShellActions = null;
            }

            CaptureStatusDot.Classes.Remove("active-pulse");
            CaptureStatusDot.Opacity = 1d;
        };
    }

    public void Initialize(MockUiStateStore state, MainWindow? ownerWindow = null,
        IScreenCaptureService? screenCapture = null, bool usesLiveCapture = false, Func<string?>? streamingProvider = null,
        Func<bool?>? liveMicrophoneEnabled = null)
    {
        if (_state is not null)
        {
            _state.SettingsChanged -= OnSharedSettingsChanged;
        }

        if (_subscribedShellActions is not null)
        {
            _subscribedShellActions.SessionStateChanged -= OnShellSessionStateChanged;
            _subscribedShellActions = null;
        }

        _state = state;
        _ownerWindow = ownerWindow;
        _screenCapture = screenCapture;
        _usesLiveCapture = usesLiveCapture;
        _streamingProvider = streamingProvider;
        _liveMicrophoneEnabled = liveMicrophoneEnabled;
        _suppressMotion = MotionPolicy.ShouldSuppressTransitions();
        _state.SettingsChanged += OnSharedSettingsChanged;
        if (_ownerWindow?.ShellActions is { } shellActions)
        {
            _subscribedShellActions = shellActions;
            _subscribedShellActions.SessionStateChanged += OnShellSessionStateChanged;
        }

        UpdateSelection();
        UpdateCaptureStatus();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
#if DEBUG
        _frameReadout.Tick += OnFrameReadoutTick;
#endif
        _suppressMotion = MotionPolicy.ShouldSuppressTransitions();
        if (_state is not null)
        {
            _state.SettingsChanged -= OnSharedSettingsChanged;
            _state.SettingsChanged += OnSharedSettingsChanged;
            UpdateSelection();
        }

        if (_ownerWindow?.ShellActions is { } shellActions)
        {
            if (_subscribedShellActions is not null)
            {
                _subscribedShellActions.SessionStateChanged -= OnShellSessionStateChanged;
            }

            _subscribedShellActions = shellActions;
            _subscribedShellActions.SessionStateChanged += OnShellSessionStateChanged;
        }

        UpdateCaptureStatus();
    }

    public void ApplyReducedMotion(bool suppressTransitions)
    {
        _suppressMotion = suppressTransitions;
        UpdateCaptureStatus();
    }

    public void SetShellForegroundActive(bool active)
    {
        if (_isShellForegroundActive == active)
        {
            return;
        }

        _isShellForegroundActive = active;
        UpdateCaptureStatus();
    }

    private void OnShellSessionStateChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateCaptureStatus();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateCaptureStatus);
        }
    }

    private void OnSharedSettingsChanged(AppSettings _)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateSelection();
            UpdateCaptureStatus();
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                UpdateSelection();
                UpdateCaptureStatus();
            });
        }
    }

    private void OnWindowCardPointerPressed(object? sender, PointerPressedEventArgs e) =>
        HandleCardPointerPressed(e, CaptureSource.Window, WindowActionButton);

    private void OnFullScreenCardPointerPressed(object? sender, PointerPressedEventArgs e) =>
        HandleCardPointerPressed(e, CaptureSource.FullScreen, FullScreenActionButton);

    private void HandleCardPointerPressed(PointerPressedEventArgs e, CaptureSource source, Button actionButton)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed || IsInsideInteractiveChild(e.Source as Visual))
        {
            return;
        }

        SelectCaptureSource(source);
        actionButton.Focus();
    }

    private static bool IsInsideInteractiveChild(Visual? source)
    {
        for (var current = source; current is not null; current = current.GetVisualParent())
        {
            if (current is Button or CheckBox)
            {
                return true;
            }
        }

        return false;
    }

    private void OnFocusSharedWindowCheckedChanged(object? sender, RoutedEventArgs e)
    {
        if (_isUpdatingFocusCheckBox || _state is null)
        {
            return;
        }

        _state.SetFocusSharedWindowOnStart(FocusSharedWindowCheckBox.IsChecked == true);
    }

    private void OnWindowSourceClick(object? sender, RoutedEventArgs e) => SelectCaptureSource(CaptureSource.Window);

    private void OnFullScreenSourceClick(object? sender, RoutedEventArgs e) => SelectCaptureSource(CaptureSource.FullScreen);

    private void SelectCaptureSource(CaptureSource source)
    {
        var changed = _state.Settings.CaptureSource != source;
        _state.SelectCaptureSourceFromCapturePage(source);
        UpdateSelection();
        if (changed)
        {
            _ownerWindow?.ShowToast("Default capture mode updated");
        }
    }

    private void UpdateCaptureStatus()
    {
        var local = _usesLiveCapture && _screenCapture?.IsCapturing == true;
        var status = CaptureViewLogic.ResolveStatus(
            SessionOverlayWindow.HasActiveSessionOverlay,
            local,
            _streamingProvider?.Invoke(),
            HomeView.IsDebugBuild);
        UpdateCaptureLabel(status.Label);
#if DEBUG
        if (local && _isShellForegroundActive && this.IsAttachedToVisualTree())
        {
            OnFrameReadoutTick(null, EventArgs.Empty);
            _frameReadout.Start();
        }
        else
        {
            _frameReadout.Stop();
        }
#endif
        CaptureStatusDot.Bind(
            Border.BackgroundProperty,
            this.GetResourceObservable(status.IsActive ? "SuccessBrush" : "AccessibleTertiaryTextBrush"));
        CaptureStatusText.Bind(
            TextBlock.ForegroundProperty,
            this.GetResourceObservable(status.IsActive ? "PrimaryTextBrush" : "SecondaryTextBrush"));

        var pulseActive = status.IsActive && IsVisible && _isShellForegroundActive && !_suppressMotion;
        CaptureStatusDot.Classes.Set("active-pulse", pulseActive);
        if (!pulseActive)
        {
            CaptureStatusDot.Opacity = 1d;
        }
    }

    private void UpdateCaptureLabel(string label)
    {
        if (_liveMicrophoneEnabled?.Invoke() is { } enabled)
        {
            label += enabled ? " · Microphone On" : " · Microphone Off";
        }

        if (CaptureStatusText.Text != label)
        {
            CaptureStatusText.Text = label;
        }

        AutomationProperties.SetName(CaptureStatusPill, $"Capture status: {label}");
    }

#if DEBUG
    private void OnFrameReadoutTick(object? sender, EventArgs e)
    {
        if (_screenCapture is { IsCapturing: true } capture)
        {
            var count = capture.CapturedFrameCount;
            var label = _streamingProvider?.Invoke() is { } provider ? $"Capture active · Streaming to {provider}" : "Capture active (local)";
            var text = capture.LastFrameMetadata is { } frame
                ? $"{label} · {count} frames · {frame.Width}x{frame.Height} · {frame.ByteCount / 1024d:0.#} KB"
                : $"{label} · 0 frames";
            if (!string.IsNullOrWhiteSpace(SessionOverlayWindow.LastOverlayDebugStatus))
            {
                text = $"{text} · {SessionOverlayWindow.LastOverlayDebugStatus}";
            }

            UpdateCaptureLabel(text);
        }
    }
#endif

    private void UpdateSelection()
    {
        var selected = _state.Settings.CaptureSource;
        var windowSelected = selected == CaptureSource.Window;
        var presentation = CaptureViewLogic.ResolveSelection(selected);

        SetSelected(WindowCard, windowSelected);
        SetSelected(FullScreenCard, !windowSelected);
        SetSelected(WindowActionButton, windowSelected);
        SetSelected(FullScreenActionButton, !windowSelected);

        WindowDefaultBadge.IsVisible = windowSelected;
        FullScreenDefaultBadge.IsVisible = !windowSelected;
        WindowCheckIcon.IsVisible = windowSelected;
        FullScreenCheckIcon.IsVisible = !windowSelected;

        WindowSelectLabel.Text = presentation.WindowActionLabel;
        FullScreenSelectLabel.Text = presentation.FullScreenActionLabel;
        ToolTip.SetTip(WindowActionButton, presentation.WindowTooltip);
        ToolTip.SetTip(FullScreenActionButton, presentation.FullScreenTooltip);

        AutomationProperties.SetName(WindowCard, presentation.WindowAccessibleName);
        AutomationProperties.SetName(WindowActionButton, presentation.WindowAccessibleName);
        AutomationProperties.SetName(FullScreenCard, presentation.FullScreenAccessibleName);
        AutomationProperties.SetName(FullScreenActionButton, presentation.FullScreenAccessibleName);

        _isUpdatingFocusCheckBox = true;
        try
        {
            FocusSharedWindowCheckBox.IsChecked = _state.Settings.FocusSharedWindowOnStart;
        }
        finally
        {
            _isUpdatingFocusCheckBox = false;
        }
    }

    private static void SetSelected(Control control, bool selected) =>
        control.Classes.Set("selected", selected);
}
