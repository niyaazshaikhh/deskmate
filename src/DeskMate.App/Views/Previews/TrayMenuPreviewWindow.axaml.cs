using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;

namespace DeskMate.App.Views.Previews;

public partial class TrayMenuPreviewWindow : Window
{
    public TrayMenuPreviewWindow()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
    }

    private void OnPreviewActionClick(object? sender, RoutedEventArgs e)
    {
        PreviewFeedback.Text = "Mock preview only; no tray action was executed.";
    }

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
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
