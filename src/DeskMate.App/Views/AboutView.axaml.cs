using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DeskMate.App.Views;

public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
    }

    public void Initialize(string version)
    {
        VersionBadge.Text = version;
    }

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        UpdateFeedback.Text = "Update check is a mock; no network request was made.";
        UpdateFeedback.IsVisible = true;
    }

    private void OnPlaceholderLinkClick(object? sender, RoutedEventArgs e)
    {
        UpdateFeedback.Text = "This placeholder destination is shown for review and will not open a website.";
        UpdateFeedback.IsVisible = true;
    }
}
