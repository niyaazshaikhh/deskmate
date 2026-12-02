using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.App.Motion;
using DeskMate.Application.Session;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ProviderDisclosureDialog : Window
{
    private bool _allowClose;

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

    private void BeginClose(bool result) =>
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));

    private void OnTermsLinkClick(object? sender, RoutedEventArgs e) => TermsLinkFeedback.IsVisible = true;

    private void OnCancelClick(object? sender, RoutedEventArgs e) => BeginClose(false);

    private void OnConfirmClick(object? sender, RoutedEventArgs e) => BeginClose(true);

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        MotionPolicy.ApplyTo(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        _ = WindowMotion.AnimateEnterAsync(
            Content as Visual ?? this,
            MotionTokens.DialogEnter,
            MotionTokens.DialogEnterFromTransform);
        DisclosureContentScroll.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose(false);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        Closed -= OnDialogClosed;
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
            BeginClose(false);
        }
    }
}
