using Avalonia.Controls;
using Avalonia.Interactivity;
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
        ApplyButton.Content = $"Use {level}";
    }

    private static void SetOption(Button option, bool selected)
    {
        option.Classes.Remove("selected");
        if (selected)
        {
            option.Classes.Add("selected");
        }

        if (option.Content is Grid grid && grid.Children.OfType<Avalonia.Controls.Shapes.Path>().LastOrDefault() is { } check)
        {
            check.IsVisible = selected;
        }
    }
}
