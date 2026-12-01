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
        var versionText = string.IsNullOrWhiteSpace(VersionBadge.Text)
            ? FormatAssemblyVersion(typeof(AboutView).Assembly.GetName().Version)
            : VersionBadge.Text;
        UpdateFeedback.Text = $"Mock check: {versionText} is current · manual updates only";
        UpdateFeedback.Opacity = 1;
    }

    private void OnPlaceholderLinkClick(object? sender, RoutedEventArgs e)
    {
        var destination = (sender as Control)?.Tag as string;
        LinkFeedback.Text = string.IsNullOrWhiteSpace(destination)
            ? "Placeholder destination is shown for review and will not open a website."
            : $"Placeholder destination: {destination} (mock only; no browser opened)";
        LinkFeedback.Opacity = 1;
    }
}
