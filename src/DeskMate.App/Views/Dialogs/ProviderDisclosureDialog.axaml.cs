using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.Application.Session;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ProviderDisclosureDialog : Window
{
    public ProviderDisclosureDialog()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        Closed += OnDialogClosed;
    }

    public ProviderDisclosureDialog(ProviderDisclosureContext context) : this()
    {
        ProviderModelText.Text = $"{context.ProviderName} · {context.ModelName}";
        SourceText.Text = $"Selected source: {context.SourceLabel}";
        MicrophoneText.Text = $"Microphone audio: {(context.MicrophoneEnabled ? "On (mock state)" : "Off")}";
    }

    private void OnTermsLinkClick(object? sender, RoutedEventArgs e) => TermsLinkFeedback.IsVisible = true;

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => Close(true);

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        DisclosureContentScroll.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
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
            Close(false);
        }
    }
}
