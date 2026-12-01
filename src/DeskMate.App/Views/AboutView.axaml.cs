using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DeskMate.App.Views;

public partial class AboutView : UserControl
{
    public AboutView()
    {
        InitializeComponent();
        VersionBadge.Text = FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version);
    }

    public static string FormatAssemblyVersion(Version? version) =>
        version is null
            ? string.Empty
            : $"v{version.Major}.{version.Minor}.{Math.Max(version.Build, 0)}";

    public void Initialize(string version)
    {
        VersionBadge.Text = string.IsNullOrWhiteSpace(version)
            ? FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version)
            : version;
    }

    private void OnCheckUpdatesClick(object? sender, RoutedEventArgs e)
    {
        UpdateFeedback.Text = "Update check is a mock; no network request was made.";
        UpdateFeedback.Opacity = 1;
    }

    private void OnPlaceholderLinkClick(object? sender, RoutedEventArgs e)
    {
        var destination = (sender as Control)?.Tag as string;
        UpdateFeedback.Text = string.IsNullOrWhiteSpace(destination)
            ? "Placeholder destination is shown for review and will not open a website."
            : $"Placeholder destination ({destination}) is shown for review and will not open a website.";
        UpdateFeedback.Opacity = 1;
    }
}
