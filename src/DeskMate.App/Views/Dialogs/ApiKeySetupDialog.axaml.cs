using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using DeskMate.App;
using DeskMate.Domain;
using System.Threading;

namespace DeskMate.App.Views.Dialogs;

public partial class ApiKeySetupDialog : Window
{
    private CancellationTokenSource? _validationCancellation;
    private string? _pendingProviderId;
    private bool _isValidating;

    public ApiKeySetupDialog()
    {
        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
    }

    public ApiKeySetupDialog(IReadOnlyList<ProviderCatalogEntry> providers, string? preferredProviderId = null) : this()
    {
        foreach (var provider in providers)
        {
            ProviderSelector.Items.Add(new ComboBoxItem
            {
                Content = provider.DisplayName,
                Tag = provider.Id
            });
        }

        if (preferredProviderId is not null)
        {
            ProviderSelector.SelectedItem = ProviderSelector.Items
                .OfType<ComboBoxItem>()
                .FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Tag as string, preferredProviderId));
        }

        if (ProviderSelector.SelectedItem is null && ProviderSelector.Items.Count > 0)
        {
            ProviderSelector.SelectedIndex = 0;
        }
    }

    private async void OnSaveClick(object? sender, RoutedEventArgs e)
    {
        if (_isValidating)
        {
            return;
        }

        if (ProviderSelector.SelectedItem is not ComboBoxItem { Tag: string providerId })
        {
            ShowValidationError("Choose a provider before continuing.");
            return;
        }

        _pendingProviderId = providerId;
        _validationCancellation = new CancellationTokenSource();
        _isValidating = true;
        SaveButton.IsEnabled = false;
        SaveFeedback.Classes.Add("pending");
        SaveFeedback.Text = "Checking the mock key format…";
        SaveFeedback.IsVisible = true;

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), _validationCancellation.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        _validationCancellation?.Dispose();
        _validationCancellation = null;

        var result = MockApiKeyValidator.Validate(ApiKeyInput.Text);
        _isValidating = false;
        SaveButton.IsEnabled = true;
        switch (result)
        {
            case MockApiKeyValidationResult.Empty:
                ShowValidationError("Enter a key before selecting Save API Key.");
                return;
            case MockApiKeyValidationResult.ControlCharacter:
                ShowValidationError("Remove control characters from the key, then try again.");
                return;
            case MockApiKeyValidationResult.Malformed:
                ShowValidationError("This mock accepts 8–256 letters, numbers, dots, underscores, or hyphens. Check the value and try again.");
                return;
        }

        MockCredentialAvailability.MarkConfigured(_pendingProviderId);
        ApiKeyInput.Clear();
        Close(true);
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingValidation();
        Close(false);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingValidation();
        Close(false);
    }

    private void ShowValidationError(string message)
    {
        _isValidating = false;
        SaveButton.IsEnabled = true;
        SaveFeedback.Classes.Remove("pending");
        SaveFeedback.Text = message;
        SaveFeedback.IsVisible = true;
        ApiKeyInput.Focus();
    }

    private void CancelPendingValidation()
    {
        _validationCancellation?.Cancel();
        _validationCancellation?.Dispose();
        _validationCancellation = null;
        _isValidating = false;
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        CancelPendingValidation();
        ApiKeyInput.Clear();
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
        }
    }

    private void OnDialogOpened(object? sender, EventArgs e)
    {
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(true);
        }

        ProviderSelector.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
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
            CancelPendingValidation();
            Close(false);
        }
    }
}

public enum MockApiKeyValidationResult
{
    Accepted,
    Empty,
    Malformed,
    ControlCharacter
}

/// <summary>Provider-neutral format check for mock UI only. Never sends or retains key text.</summary>
public static class MockApiKeyValidator
{
    public static MockApiKeyValidationResult Validate(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return MockApiKeyValidationResult.Empty;
        }

        if (value.Any(char.IsControl))
        {
            return MockApiKeyValidationResult.ControlCharacter;
        }

        if (value.Length is < 8 or > 256 || value.Any(character =>
                !(character is >= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '.' or '_' or '-')))
        {
            return MockApiKeyValidationResult.Malformed;
        }

        return MockApiKeyValidationResult.Accepted;
    }
}

/// <summary>Process-local mock credential availability flags; raw key text is never stored.</summary>
public static class MockCredentialAvailability
{
    private static readonly object Sync = new();
    private static readonly HashSet<string> ConfiguredProviders = new(StringComparer.Ordinal);

    public static bool IsConfigured(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        lock (Sync)
        {
            return ConfiguredProviders.Contains(providerId);
        }
    }

    public static void MarkConfigured(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        lock (Sync)
        {
            ConfiguredProviders.Add(providerId);
        }
    }
}
