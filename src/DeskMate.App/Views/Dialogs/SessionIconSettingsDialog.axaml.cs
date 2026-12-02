using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using DeskMate.App.Motion;
using DeskMate.App.Views.Overlay;
using DeskMate.Application;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class SessionIconSettingsDialog : Window
{
    private readonly MockUiStateStore _state;
    private readonly Window? _ownerWindow;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };
    private SessionOverlayWindow? _previewOverlay;
    private bool _initializing;
    private bool _adjustingControl;
    private bool _draggingPreview;
    private bool _contextMenuOpen;
    private bool _allowClose;

    public bool HasChanges { get; private set; }

    public SessionIconSettingsDialog() : this(new MockUiStateStore(), null)
    {
    }

    public SessionIconSettingsDialog(MockUiStateStore stateStore, Window? ownerWindow)
    {
        _state = stateStore ?? throw new ArgumentNullException(nameof(stateStore));
        _ownerWindow = ownerWindow;
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        _previewTimer.Tick += OnPreviewTimeout;
        AttachSliderPreviewHooks(OpacitySlider);
        AttachSliderPreviewHooks(SizeSlider);

        _initializing = true;
        ApplyState();
        _initializing = false;
    }

    private void AttachSliderPreviewHooks(Slider slider)
    {
        slider.AddHandler(PointerPressedEvent, (_, e) => OnSliderPointerPressed(slider, e), RoutingStrategies.Tunnel);
        slider.AddHandler(PointerReleasedEvent, (_, _) => EndSliderPointerAdjustment(), RoutingStrategies.Tunnel);
        slider.AddHandler(PointerCaptureLostEvent, (_, _) => EndSliderPointerAdjustment(), RoutingStrategies.Tunnel);
    }

    private void ApplyState()
    {
        var settings = _state.Settings;
        var opacityPercent = settings.SessionIconOpacity.Value;
        var sizePercent = settings.SessionIconSize.Value;
        var color = settings.SessionIconColor;

        OpacitySlider.Value = opacityPercent;
        OpacityValueText.Text = $"{opacityPercent}%";
        SizeSlider.Value = sizePercent;
        SizeValueText.Text = $"{sizePercent}%";
        ApplyColorChoice(color);

        SessionOverlayWindow.SetSessionAppearance(opacityPercent, sizePercent, color);
    }

    private void OnOpacityValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        if (OpacityPreviewLogic.ShouldCoerceSliderValue(e.NewValue, out var percent))
        {
            OpacitySlider.Value = percent;
            return;
        }

        if (_state.Settings.SessionIconOpacity.Value != percent)
        {
            HasChanges = true;
        }

        _state.SetSessionIconOpacity(percent);
        OpacityValueText.Text = $"{percent}%";
        TriggerLivePreview();
    }

    private void OnSizeValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        var sizePercent = OpacityPreviewLogic.ClampSizePercent(e.NewValue);
        if (Math.Abs(e.NewValue - sizePercent) > double.Epsilon)
        {
            SizeSlider.Value = sizePercent;
            return;
        }

        if (_state.Settings.SessionIconSize.Value != sizePercent)
        {
            HasChanges = true;
        }

        _state.SetSessionIconSize(sizePercent);
        SizeValueText.Text = $"{sizePercent}%";
        TriggerLivePreview();
    }

    private void OnSliderPointerPressed(Slider slider, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(slider).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _adjustingControl = true;
        _previewTimer.Stop();

        if (ReferenceEquals(slider, OpacitySlider))
        {
            var percent = OpacityPreviewLogic.ClampPercent(OpacitySlider.Value);
            if (Math.Abs(OpacitySlider.Value - percent) > double.Epsilon)
            {
                OpacitySlider.Value = percent;
            }
        }
        else if (ReferenceEquals(slider, SizeSlider))
        {
            var sizePercent = OpacityPreviewLogic.ClampSizePercent(SizeSlider.Value);
            if (Math.Abs(SizeSlider.Value - sizePercent) > double.Epsilon)
            {
                SizeSlider.Value = sizePercent;
            }
        }

        TriggerLivePreview();
    }

    private void EndSliderPointerAdjustment()
    {
        if (!_adjustingControl)
        {
            return;
        }

        _adjustingControl = false;
        if (!SessionOverlayWindow.HasActiveSessionOverlay &&
            !_draggingPreview &&
            !_contextMenuOpen &&
            _previewOverlay is { IsVisible: true })
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }
    }

    private void OnOpacityKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Home)
        {
            e.Handled = true;
            if (Math.Abs(OpacitySlider.Value - OpacityPercent.Minimum) > double.Epsilon)
            {
                OpacitySlider.Value = OpacityPercent.Minimum;
            }
            else
            {
                TriggerLivePreview();
            }

            return;
        }

        if (e.Key is Key.Left or Key.Down or Key.PageDown && OpacitySlider.Value <= OpacityPercent.Minimum)
        {
            e.Handled = true;
            OpacitySlider.Value = OpacityPercent.Minimum;
            TriggerLivePreview();
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.End)
        {
            TriggerLivePreview();
        }
    }

    private void OnSizeKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.Home or Key.End)
        {
            TriggerLivePreview();
        }
    }

    private void OnWhiteColorClick(object? sender, RoutedEventArgs e) => SelectColor(OverlayIconColor.White);

    private void OnBlackColorClick(object? sender, RoutedEventArgs e) => SelectColor(OverlayIconColor.Black);

    private void OnColorSegmentKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        if (!ReferenceEquals(focused, WhiteColorButton) && !ReferenceEquals(focused, BlackColorButton))
        {
            return;
        }

        var nextColor = ReferenceEquals(focused, WhiteColorButton)
            ? OverlayIconColor.Black
            : OverlayIconColor.White;
        SelectColor(nextColor);
        (nextColor == OverlayIconColor.White ? WhiteColorButton : BlackColorButton).Focus();
        e.Handled = true;
    }

    private void SelectColor(OverlayIconColor color)
    {
        if (_state.Settings.SessionIconColor != color)
        {
            HasChanges = true;
        }

        _state.SetSessionIconColor(color);
        ApplyColorChoice(color);
        TriggerLivePreview();
    }

    private void ApplyColorChoice(OverlayIconColor color)
    {
        SetColorOption(WhiteColorButton, "White icon style", color == OverlayIconColor.White);
        SetColorOption(BlackColorButton, "Black icon style", color == OverlayIconColor.Black);
    }

    private static void SetColorOption(Button button, string baseName, bool selected)
    {
        button.Classes.Remove("selected");
        if (selected)
        {
            button.Classes.Add("selected");
        }

        AutomationProperties.SetName(button, selected ? $"{baseName}, selected" : baseName);
    }

    private void TriggerLivePreview()
    {
        var settings = _state.Settings;
        SessionOverlayWindow.SetSessionAppearance(
            settings.SessionIconOpacity.Value,
            settings.SessionIconSize.Value,
            settings.SessionIconColor);

        switch (OpacityPreviewLogic.Evaluate(
            SessionOverlayWindow.HasActiveSessionOverlay,
            isAdjustingTrigger: true,
            pointerPressed: _adjustingControl,
            draggingPreview: _draggingPreview))
        {
            case OpacityPreviewAction.UpdateActiveOverlayOnly:
                ClosePreviewWindowOnly();
                break;
            case OpacityPreviewAction.ShowTemporaryPreviewHoldOpen:
                _previewTimer.Stop();
                EnsurePreviewOverlayVisible();
                break;
            case OpacityPreviewAction.ShowTemporaryPreviewAndScheduleHide:
                EnsurePreviewOverlayVisible();
                _previewTimer.Stop();
                _previewTimer.Start();
                break;
            case OpacityPreviewAction.HideTemporaryPreview:
                CloseTemporaryPreview();
                break;
        }
    }

    private void EnsurePreviewOverlayVisible()
    {
        if (_ownerWindow is null || !_ownerWindow.IsVisible || _ownerWindow is MainWindow { SuppressFloatingOverlay: true })
        {
            return;
        }

        if (_previewOverlay is { IsVisible: true })
        {
            return;
        }

        _previewOverlay = new SessionOverlayWindow(
            _ownerWindow,
            isTemporaryPreview: true,
            stateStore: _state,
            shellActions: (_ownerWindow as MainWindow)?.ShellActions);
        _previewOverlay.DragStarted += OnPreviewOverlayDragStarted;
        _previewOverlay.DragCompleted += OnPreviewOverlayDragCompleted;
        _previewOverlay.ContextMenuOpened += OnPreviewContextMenuOpened;
        _previewOverlay.ContextMenuClosed += OnPreviewContextMenuClosed;
        _previewOverlay.Closed += OnPreviewOverlayClosed;
        _previewOverlay.Show();
    }

    private void CloseTemporaryPreview()
    {
        _adjustingControl = false;
        _draggingPreview = false;
        _contextMenuOpen = false;
        ClosePreviewWindowOnly();
    }

    private void ClosePreviewWindowOnly()
    {
        _previewTimer.Stop();
        _draggingPreview = false;
        _contextMenuOpen = false;
        if (_previewOverlay is not null)
        {
            _previewOverlay.DragStarted -= OnPreviewOverlayDragStarted;
            _previewOverlay.DragCompleted -= OnPreviewOverlayDragCompleted;
            _previewOverlay.ContextMenuOpened -= OnPreviewContextMenuOpened;
            _previewOverlay.ContextMenuClosed -= OnPreviewContextMenuClosed;
            _previewOverlay.Closed -= OnPreviewOverlayClosed;
            _ = _previewOverlay.CloseWithMotionAsync();
            _previewOverlay = null;
        }
    }

    private void OnPreviewOverlayDragStarted(object? sender, EventArgs e)
    {
        _draggingPreview = true;
        _previewTimer.Stop();
    }

    private void OnPreviewOverlayDragCompleted(object? sender, EventArgs e)
    {
        _draggingPreview = false;
        RestartPreviewAutoHideIfIdle();
    }

    private void OnPreviewContextMenuOpened(object? sender, EventArgs e)
    {
        _contextMenuOpen = true;
        _previewTimer.Stop();
    }

    private void OnPreviewContextMenuClosed(object? sender, EventArgs e)
    {
        _contextMenuOpen = false;
        RestartPreviewAutoHideIfIdle();
    }

    private void RestartPreviewAutoHideIfIdle()
    {
        if (!SessionOverlayWindow.HasActiveSessionOverlay &&
            !_adjustingControl &&
            !_draggingPreview &&
            !_contextMenuOpen &&
            _previewOverlay is { IsVisible: true })
        {
            _previewTimer.Stop();
            _previewTimer.Start();
        }
    }

    private void OnPreviewOverlayClosed(object? sender, EventArgs e)
    {
        if (sender is SessionOverlayWindow closedWindow)
        {
            closedWindow.DragStarted -= OnPreviewOverlayDragStarted;
            closedWindow.DragCompleted -= OnPreviewOverlayDragCompleted;
            closedWindow.ContextMenuOpened -= OnPreviewContextMenuOpened;
            closedWindow.ContextMenuClosed -= OnPreviewContextMenuClosed;
            closedWindow.Closed -= OnPreviewOverlayClosed;
        }

        _draggingPreview = false;
        _contextMenuOpen = false;
        _previewOverlay = null;
    }

    private void OnPreviewTimeout(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        if (!_adjustingControl && !_draggingPreview && !_contextMenuOpen)
        {
            ClosePreviewWindowOnly();
        }
    }

    private void BeginClose() =>
        _ = WindowMotion.CloseDialogAsync(
            this,
            () => _allowClose = true,
            () =>
            {
                CloseTemporaryPreview();
                (Owner as MainWindow)?.SetModalDimOverlayVisible(false);
            });

    private void OnCloseClick(object? sender, RoutedEventArgs e) => BeginClose();

    private void OnDoneClick(object? sender, RoutedEventArgs e) => BeginClose();

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        MotionPolicy.ApplyTo(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        _ = WindowMotion.AnimateEnterAsync(
            Content as Visual ?? this,
            MotionTokens.DialogEnter,
            MotionTokens.DialogEnterFromTransform);
        OpacitySlider.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose();
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        _previewTimer.Stop();
        CloseTemporaryPreview();
        _previewTimer.Tick -= OnPreviewTimeout;
        Closed -= OnDialogClosed;
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BeginClose();
        }
    }
}
