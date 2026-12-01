using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;

namespace DeskMate.App.Views.Dialogs;

public partial class ConfirmCloseSessionDialog : Window
{
    public ConfirmCloseSessionDialog()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnHeaderPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed && e.Source is not Button)
        {
            BeginMoveDrag(e);
        }
    }

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        CancelExitButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void OnDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            Close(false);
        }
    }
}
