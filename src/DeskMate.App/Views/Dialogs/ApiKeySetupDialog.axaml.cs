using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeskMate.App;
using DeskMate.App.Motion;
using DeskMate.Application;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ApiKeySetupDialog : Window
{
    private readonly MockUiStateStore _state;
    private string? _editingProviderId;
    private string? _pendingOwnerToast;
    private bool _openedDirectlyInAddForm;
    private bool _hasAnyCredentialChange;
    private bool _allowClose;

    public ApiKeySetupDialog()
        : this(new MockUiStateStore())
    {
    }

    public ApiKeySetupDialog(
        MockUiStateStore state,
        string? preferredProviderId = null,
        bool startInAddMode = false)
    {
        _state = state ?? throw new ArgumentNullException(nameof(state));

        InitializeComponent();
        CredentialStorageDescription.Text = _state.UsesOsCredentialVault
            ? "Windows Credential Manager stores the key for your Windows account."
            : HomeView.IsDebugBuild
                ? "This preview keeps the key in memory until DeskMate closes."
                : "Keys stay in memory until DeskMate closes.";
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        ApiKeyInput.KeyDown += OnApiKeyInputKeyDown;
        _state.CatalogChanged += OnCatalogChanged;

        if (startInAddMode)
        {
            _openedDirectlyInAddForm = true;
            ShowAddForm(preferredProviderId);
        }
        else
        {
            ShowListView();
        }
    }

    private void OnCatalogChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            RefreshDialogCatalogState();
        }
        else
        {
            Dispatcher.UIThread.Post(RefreshDialogCatalogState);
        }
    }

    private void RefreshDialogCatalogState()
    {
        if (ListViewPanel.IsVisible)
        {
            RebuildConfiguredProvidersList();
            return;
        }

        if (_editingProviderId is null)
        {
            var currentId = (ProviderSelector.SelectedItem as ComboBoxItem)?.Tag as string;
            var unconfigured = _state.GetUnconfiguredProviders();
            var options = unconfigured.Count > 0 ? unconfigured : _state.Providers;
            PopulateProviderSelector(options, currentId);
        }
    }

    private void ShowListView(string? feedbackMessage = null, bool isSuccessFeedback = true)
    {
        ApiKeyInput.Clear();
        SaveFeedback.IsVisible = false;
        _editingProviderId = null;

        DialogTitleText.Text = "Set up API key";
        DialogSubtitleText.Text = "Manage locally stored provider keys. Stored keys stay masked.";

        FormViewPanel.IsVisible = false;
        FormFooterPanel.IsVisible = false;
        ListViewPanel.IsVisible = true;
        ListFooterPanel.IsVisible = true;

        if (string.IsNullOrWhiteSpace(feedbackMessage))
        {
            ListFeedbackBanner.IsVisible = false;
        }
        else
        {
            ListFeedbackText.Text = feedbackMessage;
            ListFeedbackIcon.IconData = FindIcon(isSuccessFeedback ? "IconCheckCircle" : "IconAlertCircle");
            ListFeedbackIcon.Foreground = FindBrush(isSuccessFeedback ? "SuccessBrush" : "SecondaryTextBrush");
            ListFeedbackBanner.IsVisible = true;
        }

        RebuildConfiguredProvidersList();
        ApiSetupContentScroll.ScrollToHome();
    }

    private void RebuildConfiguredProvidersList()
    {
        ConfiguredProvidersList.Children.Clear();
        var configured = _state.ConfiguredCredentials;
        var hasConfigured = configured.Count > 0;

        EmptyStatePanel.IsVisible = !hasConfigured;
        ConfiguredKeysPanel.IsVisible = hasConfigured;

        var providerCount = _state.Providers.Count;
        ConfiguredCountText.Text = providerCount == 0
            ? "No providers installed"
            : $"{configured.Count} of {providerCount} configured";

        foreach (var entry in configured)
        {
            ConfiguredProvidersList.Children.Add(BuildConfiguredProviderRow(entry));
        }

        var unconfiguredCount = _state.GetUnconfiguredProviders().Count;
        var canAddMore = providerCount > 0 && unconfiguredCount > 0;
        AddApiKeyButton.IsEnabled = canAddMore;
        EmptyAddApiKeyButton.IsEnabled = providerCount > 0;
        EmptyStateDescriptionText.Text = providerCount == 0
            ? "Open Model → Browse to install a provider before adding its key."
            : "Add a key for a provider installed in DeskMate.";
        AllProvidersConfiguredHint.Text = providerCount == 0
            ? "Install a provider in Model first before adding an API key."
            : "All installed providers have keys configured. Use Edit to replace a key.";
        AllProvidersConfiguredHint.IsVisible = !canAddMore;
    }

    private Control BuildConfiguredProviderRow(ConfiguredProviderCredential credential)
    {
        var rowGrid = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 12
        };

        var titleRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            Children =
            {
                new TextBlock
                {
                    Text = credential.ProviderDisplayName,
                    FontSize = 14,
                    FontWeight = FontWeight.SemiBold,
                    Foreground = FindBrush("PrimaryTextBrush"),
                    VerticalAlignment = VerticalAlignment.Center
                },
                new Border
                {
                    Background = FindBrush("MutedSurfaceBrush"),
                    BorderBrush = FindBrush("BorderBrush"),
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(10),
                    Height = 20,
                    Padding = new Thickness(8, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = new TextBlock
                    {
                        Text = ConfiguredProviderCredential.FixedMaskPlaceholder,
                        FontSize = 11,
                        Foreground = FindBrush("SecondaryTextBrush"),
                        VerticalAlignment = VerticalAlignment.Center
                    }
                }
            }
        };

        var leftInfo = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children =
            {
                titleRow,
                new TextBlock
                {
                    Text = credential.StatusLabel,
                    FontSize = 11.5,
                    Foreground = FindBrush("SecondaryTextBrush"),
                    TextWrapping = TextWrapping.Wrap
                }
            }
        };
        Grid.SetColumn(leftInfo, 0);
        rowGrid.Children.Add(leftInfo);

        var editButton = new Button
        {
            Content = "Edit",
            Classes = { "phase-secondary", "dialog-row-action" },
            Height = 32,
            CornerRadius = new CornerRadius(16)
        };
        AutomationProperties.SetName(editButton, $"Edit API key for {credential.ProviderDisplayName}");
        editButton.Click += (_, _) => ShowEditForm(credential.ProviderId);

        var removeButton = new Button
        {
            Content = "Remove",
            Classes = { "dialog-danger-action" },
            Height = 32,
            CornerRadius = new CornerRadius(16)
        };
        AutomationProperties.SetName(removeButton, $"Remove API key for {credential.ProviderDisplayName}");
        removeButton.Click += (_, _) => HandleRemoveProvider(credential.ProviderId, credential.ProviderDisplayName);

        var actionButtons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 8,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { editButton, removeButton }
        };
        Grid.SetColumn(actionButtons, 1);
        rowGrid.Children.Add(actionButtons);

        return new Border
        {
            Background = FindBrush("CardSurfaceBrush"),
            BorderBrush = FindBrush("BorderBrush"),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(14, 12),
            Child = rowGrid
        };
    }

    private void ShowAddForm(string? preferredProviderId = null)
    {
        ApiKeyInput.Clear();
        SaveFeedback.IsVisible = false;
        _editingProviderId = null;

        DialogTitleText.Text = "Set up API key";
        DialogSubtitleText.Text = "Choose a provider and enter a key.";
        ApiKeyFieldLabel.Text = "API key";
        ProviderHelperText.Text = !HomeView.IsDebugBuild
            ? "Use a key from your own provider account with access to the model."
            : _state.Providers.Any(provider => provider.Origin is ProviderOrigin.LocalTesting or ProviderOrigin.External)
                ? "Use an authorized key from your provider account for live integrations. Use sample keys for example providers."
                : "Use a sample key with the example providers.";

        var unconfigured = _state.GetUnconfiguredProviders();
        var options = unconfigured.Count > 0 ? unconfigured : _state.Providers;
        PopulateProviderSelector(options, preferredProviderId);
        ProviderSelector.IsEnabled = true;

        ListViewPanel.IsVisible = false;
        ListFooterPanel.IsVisible = false;
        FormViewPanel.IsVisible = true;
        FormFooterPanel.IsVisible = true;
        ApiSetupContentScroll.ScrollToHome();
        ApiKeyInput.Focus();
    }

    private void ShowEditForm(string providerId)
    {
        var provider = _state.Providers.FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Id, providerId));
        if (provider is null)
        {
            return;
        }

        ApiKeyInput.Clear();
        SaveFeedback.IsVisible = false;
        _editingProviderId = provider.Id;

        DialogTitleText.Text = "Set up API key";
        DialogSubtitleText.Text = $"Replace the stored key for {provider.DisplayName}.";
        ApiKeyFieldLabel.Text = "New API key";
        ProviderHelperText.Text = "Provider is locked while replacing its key. Saving invalidates prior session disclosure for this provider.";

        PopulateProviderSelector([provider], provider.Id);
        ProviderSelector.IsEnabled = false;

        ListViewPanel.IsVisible = false;
        ListFooterPanel.IsVisible = false;
        FormViewPanel.IsVisible = true;
        FormFooterPanel.IsVisible = true;
        ApiSetupContentScroll.ScrollToHome();
        ApiKeyInput.Focus();
    }

    private void PopulateProviderSelector(IReadOnlyList<ProviderCatalogEntry> providers, string? preferredProviderId)
    {
        ProviderSelector.Items.Clear();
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

    private void HandleRemoveProvider(string providerId, string providerDisplayName)
    {
        if (!_state.RemoveProviderCredential(providerId, out var errorMessage))
        {
            ShowListView(errorMessage ?? "The key is already absent.", isSuccessFeedback: false);
            FocusPrimaryListControl();
            return;
        }

        _hasAnyCredentialChange = true;
        _pendingOwnerToast = "API key removed";

        ShowListView($"Removed the key for {providerDisplayName}.");
        FocusPrimaryListControl();
    }

    private void OnAddApiKeyClick(object? sender, RoutedEventArgs e)
    {
        _openedDirectlyInAddForm = false;
        ShowAddForm();
    }

    private void OnFormBackClick(object? sender, RoutedEventArgs e)
    {
        _openedDirectlyInAddForm = false;
        ShowListView();
        FocusPrimaryListControl();
    }

    private void OnSaveClick(object? sender, RoutedEventArgs e) => SaveForm();

    private void SaveForm()
    {
        if (!SaveButton.IsEnabled || !FormViewPanel.IsVisible)
        {
            return;
        }

        var providerId = _editingProviderId ?? (ProviderSelector.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(providerId))
        {
            ShowValidationError("Choose a provider before continuing.");
            return;
        }

        var key = ApiKeyInput.Text?.Trim();
        ApiKeyInput.Clear();
        var outcome = ApiKeySetupLogic.TryValidateAndSave(_state, providerId, key);

        if (!outcome.Succeeded)
        {
            ShowValidationError(outcome.Message);
            return;
        }

        _hasAnyCredentialChange = true;
        _pendingOwnerToast = "API key saved";

        if (_openedDirectlyInAddForm)
        {
            BeginClose(true);
            return;
        }

        var providerName = outcome.SavedCredential?.ProviderDisplayName ?? providerId;
        var feedback = _editingProviderId is null
            ? $"Saved the key for {providerName}."
            : $"Replaced the key for {providerName}. The next session with each model will show the disclosure.";
        ShowListView(feedback);
        DoneButton.Focus();
    }

    private void BeginClose(bool result)
    {
        ApiKeyInput.Clear();
        SaveButton.IsEnabled = false;
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        if (_openedDirectlyInAddForm)
        {
            BeginClose(_hasAnyCredentialChange);
            return;
        }

        ShowListView();
        FocusPrimaryListControl();
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e) => BeginClose(_hasAnyCredentialChange);

    private void OnCloseClick(object? sender, RoutedEventArgs e) => BeginClose(_hasAnyCredentialChange);

    private void ShowValidationError(string message)
    {
        SaveFeedback.Text = message;
        SaveFeedback.IsVisible = true;
        ApiKeyInput.Focus();
    }

    private void FocusPrimaryListControl()
    {
        if (EmptyStatePanel.IsVisible)
        {
            EmptyAddApiKeyButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
        }
        else if (AddApiKeyButton.IsEnabled)
        {
            AddApiKeyButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
        }
        else
        {
            DoneButton.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
        }
    }

    private void OnApiKeyInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && FormViewPanel.IsVisible && SaveButton.IsEnabled)
        {
            e.Handled = true;
            SaveForm();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            BeginClose(_hasAnyCredentialChange);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        ApiKeyInput.Clear();
        ApiKeyInput.KeyDown -= OnApiKeyInputKeyDown;
        _state.CatalogChanged -= OnCatalogChanged;
        ConfiguredProvidersList.Children.Clear();
        Closed -= OnDialogClosed;
        if (Owner is MainWindow mainWindow)
        {
            mainWindow.SetModalDimOverlayVisible(false);
            if (!string.IsNullOrWhiteSpace(_pendingOwnerToast))
            {
                mainWindow.ShowToast(_pendingOwnerToast);
            }
        }
    }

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

        if (FormViewPanel.IsVisible)
        {
            if (ProviderSelector.IsEnabled)
            {
                ProviderSelector.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
            }
            else
            {
                ApiKeyInput.Focus(NavigationMethod.Unspecified, KeyModifiers.None);
            }
        }
        else
        {
            FocusPrimaryListControl();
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
        if (e.Key != Key.Escape)
        {
            return;
        }

        e.Handled = true;
        if (FormViewPanel.IsVisible && !_openedDirectlyInAddForm)
        {
            ShowListView();
            FocusPrimaryListControl();
            return;
        }

        BeginClose(_hasAnyCredentialChange);
    }

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush
            ? brush
            : Avalonia.Application.Current?.TryFindResource(key, ActualThemeVariant, out var appResource) == true && appResource is IBrush appBrush
                ? appBrush
                : Brushes.Gray;

    private Geometry? FindIcon(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is Geometry geometry
            ? geometry
            : Avalonia.Application.Current?.TryFindResource(key, ActualThemeVariant, out var appResource) == true && appResource is Geometry appGeometry
                ? appGeometry
                : null;
}

public enum MockApiKeyValidationResult
{
    Accepted,
    Empty,
    Malformed,
    ControlCharacter
}

public readonly record struct ApiKeySaveOutcome(
    bool Succeeded,
    string Message,
    ConfiguredProviderCredential? SavedCredential = null);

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

/// <summary>Shared validation-before-save helper; preserves existing credentials on failure without echoing secrets.</summary>
public static class ApiKeySetupLogic
{
    public static ApiKeySaveOutcome TryValidateAndSave(
        MockUiStateStore store,
        string? providerId,
        string? key)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return new ApiKeySaveOutcome(false, "Choose a provider before continuing.");
        }

        if (!store.UsesOsCredentialVault)
        {
            var formatError = MockApiKeyValidator.Validate(key) switch
            {
                MockApiKeyValidationResult.Empty => "Enter a key before selecting Save.",
                MockApiKeyValidationResult.ControlCharacter => "Remove control characters from the key, then try again.",
                MockApiKeyValidationResult.Malformed => "This preview accepts 8–256 letters, numbers, dots, underscores, or hyphens.",
                _ => null
            };
            if (formatError is not null)
            {
                return new ApiKeySaveOutcome(false, formatError);
            }
        }

        if (!store.SaveProviderCredential(providerId, key ?? string.Empty, out var errorMessage))
        {
            return new ApiKeySaveOutcome(false, errorMessage ?? "DeskMate could not save the key. Try again.");
        }

        return new ApiKeySaveOutcome(true, string.Empty, store.FindConfiguredCredential(providerId));
    }
}
