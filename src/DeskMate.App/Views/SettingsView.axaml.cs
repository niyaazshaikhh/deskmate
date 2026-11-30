using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.Styling;
using DeskMate.Application;
using DeskMate.Domain;
using DeskMate.App.Views.Dialogs;

namespace DeskMate.App.Views;

public partial class SettingsView : UserControl
{
    private MockUiStateStore _state = null!;
    private Window _owner = null!;
    private bool _initializing;
    private readonly DispatcherTimer _previewTimer = new() { Interval = TimeSpan.FromMilliseconds(1500) };

    public SettingsView()
    {
        InitializeComponent();
        _previewTimer.Tick += OnPreviewTimeout;
    }

    public void Initialize(MockUiStateStore state, Window owner)
    {
        _state = state;
        _owner = owner;
        _initializing = true;
        PopulateModelOptions();
        PopulateCaptureOptions();
        ApplyState();
        _initializing = false;
    }

    private void PopulateModelOptions()
    {
        DefaultModelSelector.Items.Clear();
        foreach (var provider in _state.Providers)
        {
            foreach (var model in provider.Models)
            {
                DefaultModelSelector.Items.Add(new ComboBoxItem
                {
                    Content = $"{model.DisplayName} · {provider.DisplayName}",
                    Tag = model.Id
                });
            }
        }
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
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Tag as string, settings.SelectedModelId));
        NoDefaultModelText.IsVisible = settings.SelectedModelId is null;

        DefaultCaptureSelector.SelectedItem = DefaultCaptureSelector.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Tag is CaptureSource source && source == settings.CaptureSource);

        SetChoice(HideToTrayChoice, settings.CloseBehavior == CloseBehavior.HideToTray);
        SetChoice(CloseApplicationChoice, settings.CloseBehavior == CloseBehavior.CloseApplication);
        ShortcutReadout.Text = settings.Shortcut.ToString();
        ApplyThemeChoice(settings.Theme);
        OpacitySlider.Value = settings.SessionIconOpacity.Value;
        UpdateOpacityPreview(settings.SessionIconOpacity.Value);
    }

    private async void OnModelSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultModelSelector.SelectedItem is not ComboBoxItem { Tag: string modelId })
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
                return;
            }

            _state.SetDefaultModelFromSettings(model.Id, level.Value);
        }
        else
        {
            _state.SetDefaultModelFromSettings(model.Id);
        }

        NoDefaultModelText.IsVisible = false;
    }

    private void OnCaptureSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_initializing || DefaultCaptureSelector.SelectedItem is not ComboBoxItem { Tag: CaptureSource source })
        {
            return;
        }

        _state.SetDefaultCaptureSourceFromSettings(source);
    }

    private void OnHideToTrayClick(object? sender, RoutedEventArgs e)
    {
        _state.SetCloseBehavior(CloseBehavior.HideToTray);
        SetChoice(HideToTrayChoice, true);
        SetChoice(CloseApplicationChoice, false);
    }

    private void OnCloseApplicationClick(object? sender, RoutedEventArgs e)
    {
        _state.SetCloseBehavior(CloseBehavior.CloseApplication);
        SetChoice(HideToTrayChoice, false);
        SetChoice(CloseApplicationChoice, true);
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
    }

    private void OnEditShortcutClick(object? sender, RoutedEventArgs e) => ShortcutFeedback.IsVisible = true;

    private async void OnSetupApiClick(object? sender, RoutedEventArgs e)
    {
        var dialog = new ApiKeySetupDialog(_state.Providers);
        await dialog.ShowDialog(_owner);
    }

    private void OnOpacityValueChanged(object? sender, RangeBaseValueChangedEventArgs e)
    {
        if (_initializing)
        {
            return;
        }

        var percent = Math.Clamp((int)Math.Round(e.NewValue), OpacityPercent.Minimum, OpacityPercent.Maximum);
        _state.SetSessionIconOpacity(percent);
        UpdateOpacityPreview(percent);
        ShowTemporaryPreview();
    }

    private void OnOpacityInteraction(object? sender, PointerPressedEventArgs e) => ShowTemporaryPreview();

    private void OnOpacityKeyDown(object? sender, KeyEventArgs e) => ShowTemporaryPreview();

    private void UpdateOpacityPreview(int percent)
    {
        OpacityValueText.Text = $"{percent}%";
        SessionIconPreview.Opacity = percent / 100d;
    }

    private void ShowTemporaryPreview()
    {
        PreviewPanel.IsVisible = true;
        _previewTimer.Stop();
        _previewTimer.Start();
    }

    private void OnPreviewTimeout(object? sender, EventArgs e)
    {
        _previewTimer.Stop();
        PreviewPanel.IsVisible = false;
    }
}
