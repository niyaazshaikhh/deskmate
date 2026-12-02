using Avalonia;
using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ThinkingLevelDialog : Window
{
    private bool _allowClose;

    public ExtendedThinkingLevel SelectedLevel { get; private set; }

    public ThinkingLevelDialog() : this(ExtendedThinkingLevel.Low)
    {
    }

    public ThinkingLevelDialog(ExtendedThinkingLevel initialLevel)
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        Closed += OnDialogClosed;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        SetSelection(initialLevel);
    }

    private void BeginClose(ExtendedThinkingLevel? result) =>
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));

    private void OnLowClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.Low);

    private void OnMediumClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.Medium);

    private void OnHighClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.High);

    private void OnApplyClick(object? sender, RoutedEventArgs e) => BeginClose(SelectedLevel);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => BeginClose(null);

    private void SetSelection(ExtendedThinkingLevel level)
    {
        SelectedLevel = level;
        SetOption(LowOption, level == ExtendedThinkingLevel.Low);
        SetOption(MediumOption, level == ExtendedThinkingLevel.Medium);
        SetOption(HighOption, level == ExtendedThinkingLevel.High);
        AutomationProperties.SetName(LowOption, $"Low, default, lower token use{(level == ExtendedThinkingLevel.Low ? ", selected" : string.Empty)}");
        AutomationProperties.SetName(MediumOption, $"Medium, more reasoning, more token use{(level == ExtendedThinkingLevel.Medium ? ", selected" : string.Empty)}");
        AutomationProperties.SetName(HighOption, $"High, highest token use{(level == ExtendedThinkingLevel.High ? ", selected" : string.Empty)}");
        ApplyButton.Content = $"Use {level}";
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

        (SelectedLevel switch
        {
            ExtendedThinkingLevel.Low => LowOption,
            ExtendedThinkingLevel.Medium => MediumOption,
            _ => HighOption
        }).Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose(null);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        Closed -= OnDialogClosed;
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            BeginClose(null);
        }
    }

    private static void SetOption(Button option, bool selected)
    {
        option.Classes.Remove("selected");
        if (selected)
        {
            option.Classes.Add("selected");
        }

        if (option.Content is Grid grid && grid.Children.OfType<LucideIcon>().LastOrDefault() is { } check)
        {
            check.IsVisible = selected;
        }
    }
}
