using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace DeskMate.App.Views.Previews;

public partial class TrayMenuPreviewWindow : Window
{
    public TrayMenuPreviewWindow()
    {
        InitializeComponent();
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    private void OnPreviewActionClick(object? sender, RoutedEventArgs e)
    {
        PreviewFeedback.Text = "Mock preview only; no tray action was executed.";
    }

    private void OnWindowOpened(object? sender, EventArgs e) => OpenDeskMatePreviewButton.Focus();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close();
        }
    }
}
