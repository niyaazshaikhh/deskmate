using System.Threading;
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
using DeskMate.Application.Session;
using DeskMate.Domain;

namespace DeskMate.App.Views.Dialogs;

public partial class ApiKeySetupDialog : Window
{
    private readonly MockUiStateStore _state;
    private readonly IReadOnlyList<ProviderCatalogEntry>? _overrideProviders;
    private readonly bool _syncLegacyAvailability;
    private CancellationTokenSource? _validationCancellation;
    private string? _editingProviderId;
    private string? _pendingOwnerToast;
    private bool _openedDirectlyInAddForm;
    private bool _hasAnyCredentialChange;
    private bool _isValidating;
    private bool _allowClose;

    private IReadOnlyList<ProviderCatalogEntry> ActiveProviders => _overrideProviders ?? _state.Providers;

    public ApiKeySetupDialog()
        : this(new MockUiStateStore(), null, preferredProviderId: null, startInAddMode: false, syncLegacyAvailability: false)
    {
    }

    public ApiKeySetupDialog(
        IReadOnlyList<ProviderCatalogEntry> providers,
        string? preferredProviderId = null,
        bool startInAddMode = false)
        : this(CreateSeededLegacyStore(providers), providers, preferredProviderId, startInAddMode, syncLegacyAvailability: true)
    {
    }

    public ApiKeySetupDialog(
        MockUiStateStore state,
        string? preferredProviderId = null,
        bool startInAddMode = false)
        : this(state ?? throw new ArgumentNullException(nameof(state)), null, preferredProviderId, startInAddMode, syncLegacyAvailability: true)
    {
    }

    private ApiKeySetupDialog(
        MockUiStateStore state,
        IReadOnlyList<ProviderCatalogEntry>? overrideProviders,
        string? preferredProviderId,
        bool startInAddMode,
        bool syncLegacyAvailability)
    {
        _state = state;
        _overrideProviders = overrideProviders;
        _syncLegacyAvailability = syncLegacyAvailability;

        InitializeComponent();
        DeskMateWindowIcon.Apply(this);
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        ResponsiveWindowSizing.FitToPrimaryWorkArea(this);
        ApiKeyInput.KeyDown += OnApiKeyInputKeyDown;
        if (_overrideProviders is null)
        {
            _state.CatalogChanged += OnCatalogChanged;
        }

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
            var options = unconfigured.Count > 0 ? unconfigured : ActiveProviders;
            PopulateProviderSelector(options, currentId);
        }
    }

    private static MockUiStateStore CreateSeededLegacyStore(IReadOnlyList<ProviderCatalogEntry> providers)
    {
        var store = new MockUiStateStore();
        foreach (var provider in providers)
        {
            if (MockCredentialAvailability.IsConfigured(provider.Id))
            {
                store.SaveMockProviderCredential(provider.Id);
            }
        }

        return store;
    }

    private void ShowListView(string? feedbackMessage = null, bool isSuccessFeedback = true)
    {
        CancelPendingValidation();
        ApiKeyInput.Clear();
        SaveFeedback.IsVisible = false;
        _editingProviderId = null;

        DialogTitleText.Text = "Set up API key";
        DialogSubtitleText.Text = "Manage API keys for reviewed providers. Stored keys are never shown.";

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

        ConfiguredCountText.Text = $"{configured.Count} of {ActiveProviders.Count} configured";

        foreach (var entry in configured)
        {
            ConfiguredProvidersList.Children.Add(BuildConfiguredProviderRow(entry));
        }

        var unconfiguredCount = _state.GetUnconfiguredProviders().Count;
        var canAddMore = unconfiguredCount > 0;
        AddApiKeyButton.IsEnabled = canAddMore;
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
        AutomationProperties.SetName(removeButton, $"Remove local API key for {credential.ProviderDisplayName}");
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
        CancelPendingValidation();
        ApiKeyInput.Clear();
        SaveFeedback.IsVisible = false;
        _editingProviderId = null;

        DialogTitleText.Text = "Set up API key";
        DialogSubtitleText.Text = "Choose a reviewed provider and enter its key.";
        ApiKeyFieldLabel.Text = "API key";
        ProviderHelperText.Text = "Select a reviewed provider shipped with DeskMate. Fictional examples for this mock; no provider is connected.";

        var unconfigured = _state.GetUnconfiguredProviders();
        var options = unconfigured.Count > 0 ? unconfigured : ActiveProviders;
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
        var provider = ActiveProviders.FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Id, providerId));
        if (provider is null)
        {
            return;
        }

        CancelPendingValidation();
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
        if (!_state.RemoveMockProviderCredential(providerId))
        {
            return;
        }

        _hasAnyCredentialChange = true;
        _pendingOwnerToast = "API key removed";
        if (_syncLegacyAvailability)
        {
            MockCredentialAvailability.MarkRemoved(providerId);
        }

        MockSessionCoordinator.NotifyProviderCredentialRemoved(providerId);
        ShowListView(
            $"Removed DeskMate's local mock key for {providerDisplayName}. Complete key revocation directly with {providerDisplayName} in your provider dashboard.",
            isSuccessFeedback: false);

        if (EmptyStatePanel.IsVisible)
        {
            EmptyAddApiKeyButton.Focus();
        }
        else if (AddApiKeyButton.IsEnabled)
        {
            AddApiKeyButton.Focus();
        }
        else
        {
            DoneButton.Focus();
        }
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

    private async void OnSaveClick(object? sender, RoutedEventArgs e) => await SaveFormAsync();

    private async Task SaveFormAsync()
    {
        if (_isValidating)
        {
            return;
        }

        var providerId = _editingProviderId ?? (ProviderSelector.SelectedItem as ComboBoxItem)?.Tag as string;
        if (string.IsNullOrWhiteSpace(providerId))
        {
            ShowValidationError("Choose a provider before continuing.");
            return;
        }

        var cts = new CancellationTokenSource();
        _validationCancellation = cts;
        _isValidating = true;
        SaveButton.IsEnabled = false;
        FormBackButton.IsEnabled = false;
        ProviderSelector.IsEnabled = false;
        SaveFeedback.Classes.Add("pending");
        SaveFeedback.Text = "Checking the mock key format…";
        SaveFeedback.IsVisible = true;

        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500), cts.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        finally
        {
            if (ReferenceEquals(_validationCancellation, cts))
            {
                _validationCancellation = null;
            }

            cts.Dispose();
        }

        var outcome = MockApiKeyManagerLogic.TryValidateAndSave(_state, providerId, ApiKeyInput.Text);
        _isValidating = false;
        SaveButton.IsEnabled = true;
        FormBackButton.IsEnabled = true;
        ProviderSelector.IsEnabled = _editingProviderId is null;

        if (!outcome.Succeeded)
        {
            ShowValidationError(outcome.Message);
            return;
        }

        _hasAnyCredentialChange = true;
        _pendingOwnerToast = "API key saved";
        if (_syncLegacyAvailability)
        {
            MockCredentialAvailability.MarkConfigured(providerId);
        }

        MockSessionCoordinator.NotifyProviderCredentialSaved(providerId);
        ApiKeyInput.Clear();

        if (_openedDirectlyInAddForm)
        {
            BeginClose(true);
            return;
        }

        var providerName = outcome.SavedCredential?.ProviderDisplayName ?? providerId;
        ShowListView(
            $"Mock key saved for {providerName}. The next session with {providerName} will re-show provider disclosure.",
            isSuccessFeedback: true);
        DoneButton.Focus();
    }

    private void BeginClose(bool result) =>
        _ = WindowMotion.CloseDialogWithResultAsync(
            this,
            result,
            () => _allowClose = true,
            () => (Owner as MainWindow)?.SetModalDimOverlayVisible(false));

    private void OnCancelClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingValidation();
        if (_openedDirectlyInAddForm)
        {
            BeginClose(_hasAnyCredentialChange);
            return;
        }

        ShowListView();
        FocusPrimaryListControl();
    }

    private void OnDoneClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingValidation();
        BeginClose(_hasAnyCredentialChange);
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e)
    {
        CancelPendingValidation();
        BeginClose(_hasAnyCredentialChange);
    }

    private void ShowValidationError(string message)
    {
        _isValidating = false;
        SaveButton.IsEnabled = true;
        FormBackButton.IsEnabled = true;
        ProviderSelector.IsEnabled = _editingProviderId is null;
        SaveFeedback.Classes.Remove("pending");
        SaveFeedback.Text = message;
        SaveFeedback.IsVisible = true;
        ApiKeyInput.Focus();
    }

    private void CancelPendingValidation()
    {
        var cancellation = _validationCancellation;
        _validationCancellation = null;
        cancellation?.Cancel();
        _isValidating = false;
        SaveButton.IsEnabled = true;
        FormBackButton.IsEnabled = true;
        ProviderSelector.IsEnabled = _editingProviderId is null;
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
        if (e.Key == Key.Enter && FormViewPanel.IsVisible && !_isValidating)
        {
            e.Handled = true;
            _ = SaveFormAsync();
        }
    }

    protected override void OnClosing(WindowClosingEventArgs e)
    {
        var isAppOrOsShutdown = e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown;
        if (!_allowClose && !isAppOrOsShutdown && !MotionPolicy.ShouldSuppressTransitions())
        {
            e.Cancel = true;
            CancelPendingValidation();
            BeginClose(_hasAnyCredentialChange);
            return;
        }

        base.OnClosing(e);
    }

    private void OnDialogClosed(object? sender, EventArgs e)
    {
        WindowMotion.CancelInFlight(Content as Visual ?? this);
        CancelPendingValidation();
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
        CancelPendingValidation();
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

public readonly record struct MockApiKeySaveOutcome(
    bool Succeeded,
    MockApiKeyValidationResult ValidationResult,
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
public static class MockApiKeyManagerLogic
{
    public static MockApiKeySaveOutcome TryValidateAndSave(
        MockUiStateStore store,
        string? providerId,
        string? rawKeyInput)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return new MockApiKeySaveOutcome(
                Succeeded: false,
                MockApiKeyValidationResult.Empty,
                "Choose a provider before continuing.");
        }

        var result = MockApiKeyValidator.Validate(rawKeyInput);
        switch (result)
        {
            case MockApiKeyValidationResult.Empty:
                return new MockApiKeySaveOutcome(false, result, "Enter a key before selecting Save.");
            case MockApiKeyValidationResult.ControlCharacter:
                return new MockApiKeySaveOutcome(false, result, "Remove control characters from the key, then try again.");
            case MockApiKeyValidationResult.Malformed:
                return new MockApiKeySaveOutcome(
                    false,
                    result,
                    "This mock accepts 8–256 letters, numbers, dots, underscores, or hyphens. Check the value and try again.");
        }

        var saved = store.SaveMockProviderCredential(providerId);
        return new MockApiKeySaveOutcome(
            Succeeded: true,
            MockApiKeyValidationResult.Accepted,
            $"Mock format accepted for {saved.ProviderDisplayName}. No key was sent or stored outside mock state.",
            saved);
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

    public static void MarkRemoved(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return;
        }

        lock (Sync)
        {
            ConfiguredProviders.Remove(providerId);
        }
    }
}
