using Avalonia.Controls;
using Avalonia.Interactivity;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ApiKeySetupDialog : Window
{
    public ApiKeySetupDialog()
    {
        InitializeComponent();
    }

    public ApiKeySetupDialog(IReadOnlyList<ProviderCatalogEntry> providers) : this()
    {
        foreach (var provider in providers)
        {
            ProviderSelector.Items.Add(new ComboBoxItem
            {
                Content = provider.DisplayName,
                Tag = provider.Id
            });
        }

        if (ProviderSelector.Items.Count > 0)
        {
            ProviderSelector.SelectedIndex = 0;
        }
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        SaveFeedback.Text = "Mock only: no key was validated or saved.";
        SaveFeedback.IsVisible = true;
        ApiKeyInput.Clear();
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        ApiKeyInput.Clear();
        Close();
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        ApiKeyInput.Clear();
        Close();
    }

    private void OnDialogClosed(object? sender, EventArgs e) => ApiKeyInput.Clear();
}
