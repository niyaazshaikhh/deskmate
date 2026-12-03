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
using DeskMate.App.Motion;
using DeskMate.Application;
using DeskMate.Application.Hotkeys;
using DeskMate.Domain;
using DeskMate.App.Views.Dialogs;
using DeskMate.App.Views.Overlay;

namespace DeskMate.App.Views;

public partial class SettingsView : UserControl
{
    private static readonly IReadOnlySet<char> MockConflictingShortcutKeys = new HashSet<char> { 'R' };
    private static readonly IReadOnlySet<char> NoMockConflictingShortcutKeys = new HashSet<char>();
    private MockUiStateStore _state = null!;
    private IGlobalHotkeyService _globalHotkeyService = NullGlobalHotkeyService.Instance;
    private Window _owner = null!;
    private bool _initializing;
    private bool _recordingShortcut;
    private bool _captureHasFocus;
    private bool _storeSubscribed;
    private InputElement? _tunnelKeyTarget;

    public SettingsView()
    {
        InitializeComponent();
        MotionPolicy.ApplyTo(this);
        AttachedToVisualTree += (_, _) =>
        {
            MotionPolicy.ApplyTo(this);
            SubscribeStore();
            if (_state is not null)
            {
                RefreshCatalogBoundModelOptions();
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _recordingShortcut = false;
            _captureHasFocus = false;
            _globalHotkeyService.SetSuspended(false);
            DetachShortcutHandlers();
            CloseTemporaryOpacityPreview();
            UnsubscribeStore();
        };
        ShortcutCaptureBox.GotFocus += (_, _) =>
        {
            if (_recordingShortcut)
            {
                _captureHasFocus = true;
            }
        };
        ShortcutCaptureBox.LostFocus += OnShortcutCaptureLostFocus;
    }

    public void Initialize(MockUiStateStore state, Window owner) =>
        Initialize(state, owner, NullGlobalHotkeyService.Instance);

    public void Initialize(MockUiStateStore state, Window owner, IGlobalHotkeyService globalHotkeyService)
    {
        UnsubscribeStore();
        _state = state;
        _globalHotkeyService = globalHotkeyService ?? NullGlobalHotkeyService.Instance;
        SubscribeStore();
        _owner = owner;
        RefreshCatalogBoundModelOptions();
        ApplyReducedMotion(MotionPolicy.ShouldSuppressTransitions());
    }

    private void SubscribeStore()
    {
        if (_storeSubscribed || _state is null)
        {
            return;
        }

        _state.CredentialsChanged += OnCredentialsChanged;
        _state.SettingsChanged += OnSettingsChanged;
        _state.CatalogChanged += OnCatalogChanged;
        _storeSubscribed = true;
    }

    private void UnsubscribeStore()
    {
        if (!_storeSubscribed || _state is null)
        {
            return;
        }

        _state.CredentialsChanged -= OnCredentialsChanged;
        _state.SettingsChanged -= OnSettingsChanged;
        _state.CatalogChanged -= OnCatalogChanged;
        _storeSubscribed = false;
    }

    private void OnCatalogChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshCatalogBoundModelOptions();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshCatalogBoundModelOptions);
        }
    }

    private void RefreshCatalogBoundModelOptions()
    {
        if (_state is null)
        {
            return;
        }

        _initializing = true;
        try
        {
            PopulateModelOptions();
            if (DefaultCaptureSelector.Items.Count == 0)
            {
                PopulateCaptureOptions();
            }

            ApplyState();
        }
        finally
        {
            _initializing = false;
        }
    }

    public void ApplyReducedMotion(bool suppressTransitions) =>
        MotionPolicy.ApplyTo(this, suppressTransitions);

    private void OnSettingsChanged(AppSettings _)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            ApplySettingsSnapshotFromStore();
        }
        else
        {
            Dispatcher.UIThread.Post(ApplySettingsSnapshotFromStore);
        }
    }

    private void ApplySettingsSnapshotFromStore()
    {
        if (_state is null)
        {
            return;
        }

        _initializing = true;
        try
        {
            ApplyState();
        }
        finally
        {
            _initializing = false;
        }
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
        var installedModels = _state.InstalledModels;
        var options = new List<SettingsModelOption>(installedModels.Count);
        foreach (var item in installedModels)
        {
            options.Add(new SettingsModelOption(item.Id, item.DisplayName));
        }

        DefaultModelSelector.ItemsSource = options;
        var hasModels = options.Count > 0;
        DefaultModelSelector.IsEnabled = hasModels;
        DefaultModelSelector.PlaceholderText = hasModels ? "Select a model…" : "No models installed";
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
        var selectedModelName = _state.FindInstalledModel(settings.SelectedModelId)?.DisplayName;
        AutomationProperties.SetName(DefaultModelSelector, selectedModelName is null ? "Default model, no model selected" : $"Default model, {selectedModelName} selected");
        AutomationProperties.SetName(DefaultCaptureSelector, $"Default capture source, {(settings.CaptureSource == CaptureSource.Window ? "Capture a Window" : "Capture full Screen")} selected");

        CloseBehaviorSelector.SelectedItem = CloseBehaviorSelector.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Tag as string, settings.CloseBehavior.ToString()));
        ShortcutReadout.Text = settings.Shortcut.ToString();
        ApplyThemeChoice(settings.Theme);
        DefaultMicrophoneOnToggle.IsChecked = settings.DefaultMicrophoneOn;
        AllowUnsignedLocalPacksCheckBox.IsChecked = settings.AllowUnsignedLocalPacks;
        SessionOverlayWindow.SetSessionAppearance(
            settings.SessionIconOpacity.Value,
            settings.SessionIconSize.Value,
            settings.SessionIconColor);
        UpdateSessionIconCardSummary();
        UpdateApiKeyCardSummary();
    }

    private async void OnModelSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultModelSelector.SelectedItem is not SettingsModelOption { Id: string modelId })
        {
            return;
        }

        var model = _state.FindInstalledModel(modelId);
        if (model is null)
        {
            return;
        }

        var mainWindow = _owner as MainWindow;
        var previousModelId = _state.Settings.SelectedModelId;
        var previousLevel = _state.Settings.ExtendedThinkingLevel;

        if (model.SupportsExtendedThinking)
        {
            var current = StringComparer.Ordinal.Equals(_state.Settings.SelectedModelId, model.QualifiedId)
                ? _state.Settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low
                : model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low;
            var level = mainWindow is not null
                ? await mainWindow.ShowModalDialogAsync<ExtendedThinkingLevel?>(
                    _ => new ThinkingLevelDialog(current),
                    suppressedResult: null,
                    returnFocusTo: DefaultModelSelector)
                : await new ThinkingLevelDialog(current).ShowDialog<ExtendedThinkingLevel?>(_owner);
            if (level is null)
            {
                _initializing = true;
                ApplyState();
                _initializing = false;
                DefaultModelSelector.Focus();
                return;
            }

            _state.SetDefaultModelFromSettings(model.QualifiedId, level.Value);
            AutomationProperties.SetName(DefaultModelSelector, $"Default model, {model.DisplayName} selected");
            DefaultModelSelector.Focus();
        }
        else
        {
            _state.SetDefaultModelFromSettings(model.QualifiedId);
            AutomationProperties.SetName(DefaultModelSelector, $"Default model, {model.DisplayName} selected");
            DefaultModelSelector.Focus();
        }

        if (!StringComparer.Ordinal.Equals(previousModelId, _state.Settings.SelectedModelId) ||
            previousLevel != _state.Settings.ExtendedThinkingLevel)
        {
            mainWindow?.ShowToast("Default model updated");
        }
    }

    private void OnCaptureSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultCaptureSelector.SelectedItem is not ComboBoxItem { Tag: CaptureSource source })
        {
            return;
        }

        var changed = _state.Settings.CaptureSource != source;
        _state.SetDefaultCaptureSourceFromSettings(source);
        AutomationProperties.SetName(DefaultCaptureSelector, $"Default capture source, {(source == CaptureSource.Window ? "Capture a Window" : "Capture full Screen")} selected");
        if (changed)
        {
            (_owner as MainWindow)?.ShowToast("Default capture mode updated");
        }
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

    private void OnDefaultMicrophoneOnChanged(object? sender, RoutedEventArgs e)
    {
        if (!_initializing && _state is not null)
        {
            _state.SetDefaultMicrophoneOn(DefaultMicrophoneOnToggle.IsChecked == true);
        }
    }

    private void OnAllowUnsignedLocalPacksChanged(object? sender, RoutedEventArgs e)
    {
        if (_initializing || _state is null)
        {
            return;
        }

        var enabled = AllowUnsignedLocalPacksCheckBox.IsChecked == true;
        if (_state.Settings.AllowUnsignedLocalPacks == enabled)
        {
            return;
        }

        _state.SetAllowUnsignedLocalPacks(enabled);
        (_owner as MainWindow)?.ShowToast(enabled
            ? "Developer mode enabled for local unsigned packs"
            : "Developer mode disabled for local unsigned packs");
    }

    private void OnLightThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.Light);

    private void OnDarkThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.Dark);

    private void OnSystemThemeClick(object? sender, RoutedEventArgs e) => ChangeTheme(AppearanceTheme.System);

    private void OnThemeSegmentKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        Button[] buttons = [LightThemeButton, DarkThemeButton, SystemThemeButton];
        AppearanceTheme[] themes = [AppearanceTheme.Light, AppearanceTheme.Dark, AppearanceTheme.System];
        var focused = TopLevel.GetTopLevel(this)?.FocusManager?.GetFocusedElement();
        var currentIndex = Array.FindIndex(buttons, button => ReferenceEquals(button, focused));
        if (currentIndex < 0)
        {
            return;
        }

        var nextIndex = e.Key == Key.Right
            ? (currentIndex + 1) % buttons.Length
            : (currentIndex + buttons.Length - 1) % buttons.Length;
        ChangeTheme(themes[nextIndex]);
        buttons[nextIndex].Focus();
        e.Handled = true;
    }

    private void ChangeTheme(AppearanceTheme theme)
    {
        _state.SetTheme(theme);
        ApplyThemeChoice(theme);
        if (Avalonia.Application.Current is { } application)
        {
            application.RequestedThemeVariant = ThemeVariantPolicy.ToAvaloniaVariant(theme);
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
        _globalHotkeyService.SetSuspended(true);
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

        var conflicts = _globalHotkeyService.IsSupported ? NoMockConflictingShortcutKeys : MockConflictingShortcutKeys;
        var result = ShortcutRecordingLogic.Process(
            e.Key,
            e.KeyModifiers,
            _state.Settings.Shortcut,
            conflicts);
        e.Handled = true;
        if (result.Status == ShortcutRecordStatus.WaitingForKey)
        {
            return;
        }

        var finalStatus = result.Status;
        var finalMessage = result.Message;

        if (result.Status == ShortcutRecordStatus.Applied && result.Shortcut is { } shortcut)
        {
            if (!_globalHotkeyService.TryRegister(shortcut, out var osConflictReason))
            {
                finalStatus = ShortcutRecordStatus.Conflict;
                finalMessage = string.IsNullOrWhiteSpace(osConflictReason)
                    ? $"{shortcut} is already in use by another app or Windows shortcut. Choose a different shortcut."
                    : osConflictReason;
            }
            else
            {
                _state.SetShortcut(shortcut);
                ShortcutReadout.Text = shortcut.ToString();
                if (_globalHotkeyService.IsSupported)
                {
                    finalMessage = $"{shortcut} is now active system-wide.";
                }

                (_owner as MainWindow)?.ShowToast($"Shortcut updated to {shortcut}");
            }
        }

        StopShortcutRecording(
            finalMessage,
            finalStatus switch
            {
                ShortcutRecordStatus.Applied => "success",
                ShortcutRecordStatus.Conflict or ShortcutRecordStatus.Invalid => "warning",
                _ => null
            });
    }

    public bool CancelShortcutRecording()
    {
        if (!_recordingShortcut)
        {
            return false;
        }

        StopShortcutRecording("Recording cancelled. The current shortcut is unchanged.");
        return true;
    }

    private void StopShortcutRecording(string message, string? feedbackClass = null, bool focusEditButton = true)
    {
        _recordingShortcut = false;
        _captureHasFocus = false;
        DetachShortcutHandlers();
        _globalHotkeyService.SetSuspended(false);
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
        if (_owner is MainWindow mainWindow)
        {
            await mainWindow.ShowModalDialogAsync<bool>(
                _ => new ApiKeySetupDialog(_state),
                suppressedResult: false,
                returnFocusTo: SettingsApiSetupButton);
        }
        else
        {
            await new ApiKeySetupDialog(_state).ShowDialog<bool>(_owner);
            SettingsApiSetupButton.Focus();
        }

        UpdateApiKeyCardSummary();
    }

    private async void OnSessionIconClick(object? sender, RoutedEventArgs e)
    {
        CloseTemporaryOpacityPreview();
        SessionIconSettingsDialog? completedDialog;
        if (_owner is MainWindow mainWindow)
        {
            completedDialog = await mainWindow.ShowModalWindowAsync(
                owner => new SessionIconSettingsDialog(_state, owner),
                SettingsSessionIconButton);
        }
        else
        {
            var dialog = new SessionIconSettingsDialog(_state, _owner);
            await dialog.ShowDialog(_owner);
            completedDialog = dialog;
            SettingsSessionIconButton.Focus();
        }

        UpdateSessionIconCardSummary();
        if (completedDialog?.HasChanges == true && _owner is MainWindow hostWindow)
        {
            hostWindow.ShowToast("Session icon settings updated");
        }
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

    private void UpdateSessionIconCardSummary()
    {
        if (_state is null)
        {
            return;
        }

        var settings = _state.Settings;
        var summary = FormatSessionIconCardStatus(
            settings.SessionIconOpacity.Value,
            settings.SessionIconSize.Value,
            settings.SessionIconColor);
        SessionIconCardStatusText.Text = summary;
        AutomationProperties.SetName(SettingsSessionIconButton, $"Session icon. {summary}");
    }

    public static string FormatApiKeyCardStatus(int configuredProviderCount) => configuredProviderCount switch
    {
        <= 0 => "View, edit, or add keys securely · No keys configured",
        1 => "View, edit, or add keys securely · 1 provider configured",
        _ => $"View, edit, or add keys securely · {configuredProviderCount} providers configured"
    };

    public static string FormatSessionIconCardStatus(int opacityPercent, int sizePercent, OverlayIconColor color)
    {
        var clampedOpacity = Math.Clamp(opacityPercent, OpacityPercent.Minimum, OpacityPercent.Maximum);
        var clampedSize = Math.Clamp(sizePercent, OverlaySizePercent.Minimum, OverlaySizePercent.Maximum);
        var colorLabel = color == OverlayIconColor.Black ? "Black" : "White";
        return $"Opacity {clampedOpacity}% · Size {clampedSize}% · {colorLabel}";
    }

    public void CloseTemporaryOpacityPreview() => SessionOverlayWindow.CloseTemporaryPreviewOverlays();
}

public enum OpacityPreviewAction
{
    None,
    ShowTemporaryPreviewHoldOpen,
    ShowTemporaryPreviewAndScheduleHide,
    UpdateActiveOverlayOnly,
    HideTemporaryPreview
}

/// <summary>Pure decision rules for floating overlay preview visibility, size, and opacity range clamping.</summary>
public static class OpacityPreviewLogic
{
    public static int ClampPercent(double value) => double.IsNaN(value) || double.IsInfinity(value)
        ? OpacityPercent.Maximum
        : Math.Clamp((int)Math.Round(value), OpacityPercent.Minimum, OpacityPercent.Maximum);

    public static int ClampSizePercent(double value) => double.IsNaN(value) || double.IsInfinity(value)
        ? OverlaySizePercent.Default
        : Math.Clamp((int)Math.Round(value), OverlaySizePercent.Minimum, OverlaySizePercent.Maximum);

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
