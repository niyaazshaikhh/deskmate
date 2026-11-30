using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskMate.Application.Session;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ProviderDisclosureDialog : Window
{
    public ProviderDisclosureDialog()
    {
        InitializeComponent();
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
}
