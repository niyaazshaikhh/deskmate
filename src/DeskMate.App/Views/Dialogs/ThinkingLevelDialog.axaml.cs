using Avalonia.Controls;
using Avalonia.Automation;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.App.Controls;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ThinkingLevelDialog : Window
{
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

    private void OnLowClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.Low);

    private void OnMediumClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.Medium);

    private void OnHighClick(object? sender, RoutedEventArgs e) => SetSelection(ExtendedThinkingLevel.High);

    private void OnApplyClick(object? sender, RoutedEventArgs e) => Close((ExtendedThinkingLevel?)SelectedLevel);

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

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
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        (SelectedLevel switch
        {
            ExtendedThinkingLevel.Low => LowOption,
            ExtendedThinkingLevel.Medium => MediumOption,
            _ => HighOption
        }).Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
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
            Close(null);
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
