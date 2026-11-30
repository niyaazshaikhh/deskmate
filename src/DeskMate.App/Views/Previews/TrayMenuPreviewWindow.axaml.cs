using Avalonia.Controls;
using Avalonia.Interactivity;

namespace DeskMate.App.Views.Previews;

public partial class TrayMenuPreviewWindow : Window
{
    public TrayMenuPreviewWindow()
    {
        InitializeComponent();
    }

    private void OnPreviewActionClick(object? sender, RoutedEventArgs e)
    {
        PreviewFeedback.Text = "Mock preview only; no tray action was executed.";
    }
}
