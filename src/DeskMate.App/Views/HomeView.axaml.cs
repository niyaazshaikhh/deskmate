using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DeskMate.App.Views;

public partial class HomeView : UserControl
{
    private Action<string> _navigate = static _ => { };

    public HomeView()
    {
        InitializeComponent();
    }

    public void SetNavigationHandler(Action<string> navigate) => _navigate = navigate;

    private void OnQuickStartClick(object? sender, RoutedEventArgs e) => _navigate("Model");

    private void OnRecentActivityClick(object? sender, RoutedEventArgs e) => _navigate("History");

    private void OnStartSessionClick(object? sender, RoutedEventArgs e) => StartSessionFeedback.IsVisible = true;
}
