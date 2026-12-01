using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Controls.Primitives;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Styling;
using Avalonia.VisualTree;
using DeskMate.Application;
using DeskMate.Domain;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;

namespace DeskMate.App.Views;

public partial class SettingsView : UserControl
{
    private static readonly IReadOnlySet<char> MockConflictingShortcutKeys = new HashSet<char> { 'R' };
    private MockUiStateStore _state = null!;
    private Window _owner = null!;
    private bool _initializing;
    private bool _recordingShortcut;
    private bool _captureHasFocus;
    private bool _adjustingOpacity;
    private bool _draggingPreview;
    private InputElement? _tunnelKeyTarget;
    private SessionOverlayWindow? _previewOverlay;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(1200) };

    public SettingsView()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) =>
        {
            _recordingShortcut = false;
            _captureHasFocus = false;
            DetachShortcutHandlers();
            CloseTemporaryOpacityPreview();
            if (_state is not null)
            {
                _state.CredentialsChanged -= OnCredentialsChanged;
            }
        };
        ShortcutCaptureBox.GotFocus += (_, _) =>
        {
            if (_recordingShortcut)
            {
                _captureHasFocus = true;
            }
        };
        ShortcutCaptureBox.LostFocus += OnShortcutCaptureLostFocus;
        _previewTimer.Tick += OnPreviewTimeout;
        OpacitySlider.AddHandler(PointerPressedEvent, OnOpacityPointerPressed, RoutingStrategies.Tunnel);
        OpacitySlider.AddHandler(PointerReleasedEvent, OnOpacityPointerReleased, RoutingStrategies.Tunnel);
        OpacitySlider.AddHandler(PointerCaptureLostEvent, OnOpacityPointerCaptureLost, RoutingStrategies.Tunnel);
    }

    public void Initialize(MockUiStateStore state, Window owner)
    {
        if (_state is not null)
        {
            _state.CredentialsChanged -= OnCredentialsChanged;
        }

        _state = state;
        _state.CredentialsChanged += OnCredentialsChanged;
        _owner = owner;
        _initializing = true;
        PopulateModelOptions();
        PopulateCaptureOptions();
        ApplyState();
        _initializing = false;
    }

    private void OnCredentialsChanged()
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            UpdateApiKeyCardSummary();
        }
        else
        {
            Dispatcher.UIThread.Post(UpdateApiKeyCardSummary);
        }
    }

    public void FocusKeyboardShortcutEdit()
    {
        ShortcutEditButton.BringIntoView();
        ShortcutEditButton.Focus();
    }

    private void PopulateModelOptions()
    {
        var options = new List<SettingsModelOption>();
        foreach (var provider in _state.Providers)
        {
            foreach (var model in provider.Models)
            {
                options.Add(new SettingsModelOption(model.Id, model.DisplayName));
            }
        }

        DefaultModelSelector.ItemsSource = options;
    }

    private void PopulateCaptureOptions()
    {
        DefaultCaptureSelector.Items.Clear();
        DefaultCaptureSelector.Items.Add(new ComboBoxItem { Content = "Capture a Window", Tag = CaptureSource.Window });
        DefaultCaptureSelector.Items.Add(new ComboBoxItem { Content = "Capture full Screen", Tag = CaptureSource.FullScreen });
    }

    private void ApplyState()
    {
        var settings = _state.Settings;
        DefaultModelSelector.SelectedItem = DefaultModelSelector.Items
            .OfType<SettingsModelOption>()
            .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Id, settings.SelectedModelId));

        DefaultCaptureSelector.SelectedItem = DefaultCaptureSelector.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag is CaptureSource source && source == settings.CaptureSource);
        var selectedModelName = settings.SelectedModelId is null ? null : MockModelCatalog.FindModel(settings.SelectedModelId)?.DisplayName;
        AutomationProperties.SetName(DefaultModelSelector, selectedModelName is null ? "Default model, no model selected" : $"Default model, {selectedModelName} selected");
        AutomationProperties.SetName(DefaultCaptureSelector, $"Default capture source, {(settings.CaptureSource == CaptureSource.Window ? "Capture a Window" : "Capture full Screen")} selected");

        CloseBehaviorSelector.SelectedItem = CloseBehaviorSelector.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Tag as string, settings.CloseBehavior.ToString()));
        ShortcutReadout.Text = settings.Shortcut.ToString();
        ApplyThemeChoice(settings.Theme);
        var opacityPercent = settings.SessionIconOpacity.Value;
        SessionOverlayWindow.SetSessionOpacity(opacityPercent);
        OpacitySlider.Value = opacityPercent;
        OpacityValueText.Text = $"{opacityPercent}%";
        UpdateFloatingOpacityPreview(opacityPercent, startAdjustmentPreview: false);
        UpdateApiKeyCardSummary();
    }

    private async void OnModelSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultModelSelector.SelectedItem is not SettingsModelOption { Id: string modelId })
        {
            return;
        }

        var model = MockModelCatalog.FindModel(modelId);
        if (model is null)
        {
            return;
        }

        if (model.SupportsExtendedThinking)
        {
            var current = StringComparer.Ordinal.Equals(_state.Settings.SelectedModelId, model.Id)
                ? _state.Settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low
                : model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low;
            var dialog = new ThinkingLevelDialog(current);
            var level = await dialog.ShowDialog<ExtendedThinkingLevel?>(_owner);
            if (level is null)
            {
                _initializing = true;
                ApplyState();
                _initializing = false;
                DefaultModelSelector.Focus();
                return;
            }

            _state.SetDefaultModelFromSettings(model.Id, level.Value);
            AutomationProperties.SetName(DefaultModelSelector, $"Default model, {model.DisplayName} selected");
            DefaultModelSelector.Focus();
        }
        else
        {
            _state.SetDefaultModelFromSettings(model.Id);
            AutomationProperties.SetName(DefaultModelSelector, $"Default model, {model.DisplayName} selected");
            DefaultModelSelector.Focus();
        }

    }

    private void OnCaptureSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultCaptureSelector.SelectedItem is not ComboBoxItem { Tag: CaptureSource source })
        {
            return;
        }

        _state.SetDefaultCaptureSourceFromSettings(source);
        AutomationProperties.SetName(DefaultCaptureSelector, $"Default capture source, {(source == CaptureSource.Window ? "Capture a Window" : "Capture full Screen")} selected");
    }

    private void OnCloseBehaviorSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || CloseBehaviorSelector.SelectedItem is not ComboBoxItem { Tag: string behavior } ||
            !Enum.TryParse<CloseBehavior>(behavior, out var closeBehavior))
        {
            return;
        }

        _state.SetCloseBehavior(closeBehavior);
    }

    private void OnLightThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.Light);

    private void OnDarkThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.Dark);

    private void OnSystemThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.System);

    private void ChangeTheme(AppearanceTheme theme)
    {
        _state.SetTheme(theme);
        ApplyThemeChoice(theme);
        if (Avalonia.Application.Current is { } application)
        {
            application.RequestedThemeVariant = theme switch
            {
                AppearanceTheme.Light => ThemeVariant.Light,
                AppearanceTheme.Dark => ThemeVariant.Dark,
                _ => ThemeVariant.Default
            };
        }
    }

    private void ApplyThemeChoice(AppearanceTheme theme)
    {
        SetChoice(LightThemeButton, theme == AppearanceTheme.Light);
        SetChoice(DarkThemeButton, theme == AppearanceTheme.Dark);
        SetChoice(SystemThemeButton, theme == AppearanceTheme.System);
    }

    private static void SetChoice(Button button, bool selected)
    {
        button.Classes.Remove("selected");
        if (selected)
        {
            button.Classes.Add("selected");
        }

        var accessibleName = AutomationProperties.GetName(button) ?? button.Content?.ToString() ?? "Option";
        if (accessibleName.EndsWith(", selected", StringComparison.Ordinal))
        {
            accessibleName = accessibleName[..^10];
        }

        AutomationProperties.SetName(button, selected ? $"{accessibleName}, selected" : accessibleName);
    }

    private void OnEditShortcutClick(object? sender, RoutedEventArgs e)
    {
        _recordingShortcut = true;
        _captureHasFocus = false;
        ShortcutFeedback.IsVisible = false;
        ShortcutFeedback.Classes.Remove("success");
        ShortcutFeedback.Classes.Remove("warning");
        ShortcutRestingHint.IsVisible = false;
        ShortcutRecordingHint.IsVisible = true;
        ShortcutCurrentPanel.IsHitTestVisible = false;
        ShortcutCurrentPanel.Opacity = 0;
        ShortcutCaptureBox.Text = "Ctrl + Alt + [key]";
        ShortcutRecordingPanel.IsVisible = true;
        ShortcutRecordingPanel.Opacity = 1;
        AttachShortcutHandlers();
        Dispatcher.UIThread.Post(() =>
        {
            if (_recordingShortcut)
            {
                ShortcutCaptureBox.Focus();
            }
        });
    }

    private void AttachShortcutHandlers()
    {
        DetachShortcutHandlers();
        _tunnelKeyTarget = (_owner as InputElement) ?? this;
        _tunnelKeyTarget.AddHandler(KeyDownEvent, OnShortcutCaptureKeyDown, RoutingStrategies.Tunnel);
        _tunnelKeyTarget.AddHandler(PointerPressedEvent, OnShortcutOutsidePointerPressed, RoutingStrategies.Tunnel);
    }

    private void DetachShortcutHandlers()
    {
        if (_tunnelKeyTarget is null)
        {
            return;
        }

        _tunnelKeyTarget.RemoveHandler(KeyDownEvent, OnShortcutCaptureKeyDown);
        _tunnelKeyTarget.RemoveHandler(PointerPressedEvent, OnShortcutOutsidePointerPressed);
        _tunnelKeyTarget = null;
    }

    private void OnShortcutOutsidePointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!_recordingShortcut)
        {
            return;
        }

        if (IsInsideControl(e.Source as Visual, ShortcutCaptureBox))
        {
            ShortcutCaptureBox.Focus();
            return;
        }

        StopShortcutRecording("Recording cancelled. The current shortcut is unchanged.", focusEditButton: false);
    }

    private void OnShortcutCaptureLostFocus(object? sender, RoutedEventArgs e)
    {
        if (!_recordingShortcut || !_captureHasFocus)
        {
            return;
        }

        StopShortcutRecording("Recording cancelled. The current shortcut is unchanged.", focusEditButton: false);
    }

    private static bool IsInsideControl(Visual? source, Visual target)
    {
        for (var current = source; current is not null; current = Avalonia.VisualTree.VisualExtensions.GetVisualParent(current))
        {
            if (ReferenceEquals(current, target))
            {
                return true;
            }
        }

        return false;
    }

    private void OnShortcutCaptureKeyDown(object? sender, KeyEventArgs e)
    {
        if (!_recordingShortcut)
        {
            return;
        }

        var result = ShortcutRecordingLogic.Process(
            e.Key,
            e.KeyModifiers,
            _state.Settings.Shortcut,
            MockConflictingShortcutKeys);
        e.Handled = true;
        if (result.Status == ShortcutRecordStatus.WaitingForKey)
        {
            return;
        }

        if (result.Status == ShortcutRecordStatus.Applied && result.Shortcut is { } shortcut)
        {
            _state.SetShortcut(shortcut);
            ShortcutReadout.Text = shortcut.ToString();
        }

        StopShortcutRecording(
            result.Message,
            result.Status switch
            {
                ShortcutRecordStatus.Applied => "success",
                ShortcutRecordStatus.Conflict or ShortcutRecordStatus.Invalid => "warning",
                _ => null
            });
    }

    private void StopShortcutRecording(string message, string? feedbackClass = null, bool focusEditButton = true)
    {
        _recordingShortcut = false;
        _captureHasFocus = false;
        DetachShortcutHandlers();
        ShortcutRecordingPanel.Opacity = 0;
        ShortcutRecordingPanel.IsVisible = false;
        ShortcutCurrentPanel.IsHitTestVisible = true;
        ShortcutCurrentPanel.Opacity = 1;
        ShortcutRecordingHint.IsVisible = false;
        ShortcutRestingHint.IsVisible = false;
        ShortcutFeedback.Text = message;
        ToolTip.SetTip(ShortcutFeedback, message);
        ShortcutFeedback.Classes.Remove("success");
        ShortcutFeedback.Classes.Remove("warning");
        if (feedbackClass is not null)
        {
            ShortcutFeedback.Classes.Add(feedbackClass);
        }

        ShortcutFeedback.IsVisible = true;
        if (focusEditButton)
        {
            ShortcutEditButton.Focus();
        }
    }

    private async void OnSetupApiClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new ApiKeySetupDialog(_state);
        await dialog.ShowDialog<bool>(_owner);
        UpdateApiKeyCardSummary();
        SettingsApiSetupButton.Focus();
    }

    private void UpdateApiKeyCardSummary()
    {
        if (_state is null)
        {
            return;
        }

        var statusText = FormatApiKeyCardStatus(_state.ConfiguredCredentials.Count);
        ApiKeyCardStatusText.Text = statusText;
        AutomationProperties.SetName(SettingsApiSetupButton, $"Set up API key. {statusText}");
    }

    public static string FormatApiKeyCardStatus(int configuredProviderCount) => configuredProviderCount switch
    {
        <= 0 => "View, edit, or add keys securely · No keys configured",
        1 => "View, edit, or add keys securely · 1 provider configured",
        _ => $"View, edit, or add keys securely · {configuredProviderCount} providers configured"
    };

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

        _state.SetSessionIconOpacity(percent);
        OpacityValueText.Text = $"{percent}%";
        UpdateFloatingOpacityPreview(percent, startAdjustmentPreview: true);
    }

    private void OnOpacityPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(OpacitySlider).Properties.IsLeftButtonPressed)
        {
            return;
        }

        _adjustingOpacity = true;
        _previewTimer.Stop();
        var percent = CurrentOpacityPercent();
        if (Math.Abs(OpacitySlider.Value - percent) > double.Epsilon)
        {
            OpacitySlider.Value = percent;
        }

        UpdateFloatingOpacityPreview(percent, startAdjustmentPreview: true);
    }

    private void OnOpacityPointerReleased(object? sender, PointerReleasedEventArgs e) => EndPointerOpacityAdjustment();

    private void OnOpacityPointerCaptureLost(object? sender, PointerCaptureLostEventArgs e) => EndPointerOpacityAdjustment();

    private void EndPointerOpacityAdjustment()
    {
        if (!_adjustingOpacity)
        {
            return;
        }

        _adjustingOpacity = false;
        if (!IsMockSessionActive() && !_draggingPreview)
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
                UpdateFloatingOpacityPreview(OpacityPercent.Minimum, startAdjustmentPreview: true);
            }

            return;
        }

        if (e.Key is Key.Left or Key.Down or Key.PageDown && OpacitySlider.Value <= OpacityPercent.Minimum)
        {
            e.Handled = true;
            OpacitySlider.Value = OpacityPercent.Minimum;
            UpdateFloatingOpacityPreview(OpacityPercent.Minimum, startAdjustmentPreview: true);
            return;
        }

        if (e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown or Key.End)
        {
            UpdateFloatingOpacityPreview(CurrentOpacityPercent(), startAdjustmentPreview: true);
        }
    }

    public void CloseTemporaryOpacityPreview()
    {
        _adjustingOpacity = false;
        _draggingPreview = false;
        ClosePreviewWindowOnly();
    }

    private int CurrentOpacityPercent() => OpacityPreviewLogic.ClampPercent(OpacitySlider.Value);

    private void UpdateFloatingOpacityPreview(int percent, bool startAdjustmentPreview)
    {
        SessionOverlayWindow.SetSessionOpacity(percent);
        var hasActiveSessionOverlay = IsMockSessionActive();
        switch (OpacityPreviewLogic.Evaluate(hasActiveSessionOverlay, startAdjustmentPreview, _adjustingOpacity, _draggingPreview))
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
                CloseTemporaryOpacityPreview();
                break;
        }
    }

    private void EnsurePreviewOverlayVisible()
    {
        if (_owner is null || !_owner.IsVisible)
        {
            return;
        }

        if (_previewOverlay is { IsVisible: true })
        {
            return;
        }

        _previewOverlay = new SessionOverlayWindow(_owner, isTemporaryPreview: true, stateStore: _state);
        _previewOverlay.DragStarted += OnPreviewOverlayDragStarted;
        _previewOverlay.DragCompleted += OnPreviewOverlayDragCompleted;
        _previewOverlay.Closed += OnPreviewOverlayClosed;
        _previewOverlay.Show(_owner);
    }

    private void ClosePreviewWindowOnly()
    {
        _previewTimer.Stop();
        _draggingPreview = false;
        if (_previewOverlay is not null)
        {
            _previewOverlay.DragStarted -= OnPreviewOverlayDragStarted;
            _previewOverlay.DragCompleted -= OnPreviewOverlayDragCompleted;
            _previewOverlay.Closed -= OnPreviewOverlayClosed;
            _previewOverlay.Close();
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
        if (!IsMockSessionActive() && !_adjustingOpacity && _previewOverlay is { IsVisible: true })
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
            closedWindow.Closed -= OnPreviewOverlayClosed;
        }

        _draggingPreview = false;
        _previewOverlay = null;
    }

    private void OnPreviewTimeout(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        if (!_adjustingOpacity && !_draggingPreview)
        {
            ClosePreviewWindowOnly();
        }
    }

    private static bool IsMockSessionActive() => SessionOverlayWindow.HasActiveSessionOverlay;
}

public enum OpacityPreviewAction
{
    None,
    ShowTemporaryPreviewHoldOpen,
    ShowTemporaryPreviewAndScheduleHide,
    UpdateActiveOverlayOnly,
    HideTemporaryPreview
}

/// <summary>Pure decision rules for floating opacity preview visibility and range clamping.</summary>
public static class OpacityPreviewLogic
{
    public static int ClampPercent(double value) => double.IsNaN(value) || double.IsInfinity(value)
        ? OpacityPercent.Maximum
        : Math.Clamp((int)Math.Round(value), OpacityPercent.Minimum, OpacityPercent.Maximum);

    public static bool ShouldCoerceSliderValue(double rawSliderValue, out int clampedPercent)
    {
        clampedPercent = ClampPercent(rawSliderValue);
        return Math.Abs(rawSliderValue - clampedPercent) > double.Epsilon;
    }

    public static OpacityPreviewAction Evaluate(
        bool hasActiveSessionOverlay,
        bool isAdjustingTrigger,
        bool pointerPressed) =>
        Evaluate(hasActiveSessionOverlay, isAdjustingTrigger, pointerPressed, draggingPreview: false);

    public static OpacityPreviewAction Evaluate(
        bool hasActiveSessionOverlay,
        bool isAdjustingTrigger,
        bool pointerPressed,
        bool draggingPreview)
    {
        if (hasActiveSessionOverlay)
        {
            return OpacityPreviewAction.UpdateActiveOverlayOnly;
        }

        if (draggingPreview)
        {
            return OpacityPreviewAction.ShowTemporaryPreviewHoldOpen;
        }

        if (!isAdjustingTrigger)
        {
            return OpacityPreviewAction.HideTemporaryPreview;
        }

        return pointerPressed
            ? OpacityPreviewAction.ShowTemporaryPreviewHoldOpen
            : OpacityPreviewAction.ShowTemporaryPreviewAndScheduleHide;
    }
}

public sealed record SettingsModelOption(string Id, string Label);

public enum ShortcutRecordStatus
{
    WaitingForKey,
    Applied,
    Conflict,
    Invalid,
    Cancelled
}

public readonly record struct ShortcutRecordingResult(
    ShortcutRecordStatus Status,
    SessionShortcut? Shortcut,
    string Message);

/// <summary>Pure app-focused shortcut capture rules; this does not inspect global/system bindings.</summary>
public static class ShortcutRecordingLogic
{
    public static ShortcutRecordingResult Process(
        Key key,
        KeyModifiers modifiers,
        SessionShortcut current,
        IReadOnlySet<char> conflictingMockKeys)
    {
        if (key == Key.Escape)
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.Cancelled,
                current,
                "Recording cancelled. The current shortcut is unchanged.");
        }

        if ((modifiers & (KeyModifiers.Shift | KeyModifiers.Meta)) != 0 || IsDisallowedModifier(key))
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.Invalid,
                current,
                "Shift and Windows/Meta modifiers cannot be used. The current shortcut is unchanged; select Edit to try again.");
        }

        if (IsFixedModifier(key))
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.WaitingForKey,
                current,
                "Ctrl + Alt are fixed. Press one additional letter or number key.");
        }

        if (modifiers != KeyModifiers.None && modifiers != (KeyModifiers.Control | KeyModifiers.Alt))
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.Invalid,
                current,
                "Use one key on its own or Ctrl + Alt together; Ctrl-only and Alt-only cannot be used. The current shortcut is unchanged; select Edit to try again.");
        }

        if (!TryGetShortcutCharacter(key, out var character))
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.Invalid,
                current,
                "That key is not supported. The current shortcut is unchanged; select Edit to try again.");
        }

        var candidate = new SessionShortcut(character);
        if (conflictingMockKeys.Contains(candidate.Key))
        {
            return new ShortcutRecordingResult(
                ShortcutRecordStatus.Conflict,
                current,
                $"Mock conflict for {candidate}; the current shortcut is unchanged. Select Edit to try again.");
        }

        return new ShortcutRecordingResult(
            ShortcutRecordStatus.Applied,
            candidate,
            $"{candidate} applied in this mock. No system hotkey was registered.");
    }

    public static bool TryGetShortcutCharacter(Key key, out char character)
    {
        var name = key.ToString();
        if (name.Length == 1 && name[0] is >= 'A' and <= 'Z')
        {
            character = name[0];
            return true;
        }

        if (name.Length == 2 && name[0] == 'D' && name[1] is >= '0' and <= '9')
        {
            character = name[1];
            return true;
        }

        if (name.StartsWith("NumPad", StringComparison.Ordinal) && name.Length == 7 && name[^1] is >= '0' and <= '9')
        {
            character = name[^1];
            return true;
        }

        character = default;
        return false;
    }

    private static bool IsFixedModifier(Key key) => key is
        Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt;

    private static bool IsDisallowedModifier(Key key) => key is
        Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin;
}
