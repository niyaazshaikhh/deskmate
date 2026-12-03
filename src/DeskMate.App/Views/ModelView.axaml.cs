using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using DeskMate.App.Controls;
using DeskMate.App.Motion;
using DeskMate.App.Views.Dialogs;
using DeskMate.Application;
using DeskMate.Application.Catalog;
using DeskMate.Domain;

namespace DeskMate.App.Views;

public partial class ModelView : UserControl
{
    private enum CatalogTab
    {
        Installed,
        Browse
    }

    private readonly List<(Button Button, EventHandler<RoutedEventArgs> Handler)> _dynamicClickHandlers = [];
    private MockUiStateStore _state = null!;
    private IModelCatalogService _catalogService = null!;
    private Window _owner = null!;
    private CancellationTokenSource? _catalogOperationCts;
    private CatalogTab _activeTab = CatalogTab.Installed;
    private bool _catalogSubscribed;

    public ModelView()
    {
        InitializeComponent();
        ConfigureDebugControls();
        AttachedToVisualTree += OnModelAttachedToVisualTree;
        DetachedFromVisualTree += OnModelDetachedFromVisualTree;
    }

    public void Initialize(MockUiStateStore state, Window owner) =>
        Initialize(state, (state ?? throw new ArgumentNullException(nameof(state))).CatalogService, owner);

    public void Initialize(MockUiStateStore state, IModelCatalogService catalogService, Window owner)
    {
        UnsubscribeCatalogEvents();
        _state = state ?? throw new ArgumentNullException(nameof(state));
        _catalogService = catalogService ?? throw new ArgumentNullException(nameof(catalogService));
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        SubscribeCatalogEvents();
        ConfigureDebugControls();
        UpdateToolbarState();
        RenderCatalog();
        TriggerDueAutoRefresh();
    }

    private void OnModelAttachedToVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        if (_state is null || _catalogService is null)
        {
            return;
        }

        SubscribeCatalogEvents();
        UpdateToolbarState();
        if (ModelCards.Children.Count == 0)
        {
            RenderCatalog();
        }

        TriggerDueAutoRefresh();
    }

    private void TriggerDueAutoRefresh()
    {
        if (_catalogService is RemoteModelCatalogService { IsAutoRefreshDue: true } remoteCatalog &&
            _catalogOperationCts is null)
        {
            _ = ExecuteCatalogActionAsync(
                async token =>
                {
                    await remoteCatalog.RefreshIfDueAsync(token);
                    return false;
                },
                string.Empty);
        }
    }

    private void OnModelDetachedFromVisualTree(object? sender, VisualTreeAttachmentEventArgs e)
    {
        CancelPendingCatalogOperation();
        UnsubscribeCatalogEvents();
        ClearRenderedCards();
    }

    private void SubscribeCatalogEvents()
    {
        if (_catalogSubscribed || _catalogService is null || _state is null)
        {
            return;
        }

        _catalogService.CatalogChanged += OnCatalogChanged;
        _state.SettingsChanged += OnSettingsChanged;
        _catalogSubscribed = true;
    }

    private void UnsubscribeCatalogEvents()
    {
        if (!_catalogSubscribed || _catalogService is null || _state is null)
        {
            return;
        }

        _catalogService.CatalogChanged -= OnCatalogChanged;
        _state.SettingsChanged -= OnSettingsChanged;
        _catalogSubscribed = false;
    }

    private void ConfigureDebugControls()
    {
#if DEBUG
        DebugRegistryPreviewPanel.IsVisible = _catalogService is MockModelCatalogService;
        if (_catalogService is MockModelCatalogService mockCatalog)
        {
            MockOfflineToggle.IsChecked = mockCatalog.IsOfflineCache;
        }
#else
        DebugRegistryPreviewPanel.IsVisible = false;
#endif
    }

    private void OnCatalogChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            HandleCatalogStateRefresh();
        }
        else
        {
            Dispatcher.UIThread.Post(HandleCatalogStateRefresh);
        }
    }

    private void OnSettingsChanged(AppSettings _)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            if (_activeTab == CatalogTab.Installed)
            {
                RenderCatalog();
            }
        }
        else
        {
            Dispatcher.UIThread.Post(() =>
            {
                if (_activeTab == CatalogTab.Installed)
                {
                    RenderCatalog();
                }
            });
        }
    }

    private void HandleCatalogStateRefresh()
    {
        if (_state is null || _catalogService is null)
        {
            return;
        }

        UpdateToolbarState();
        RenderCatalog();
    }

    private void UpdateToolbarState()
    {
        if (_catalogService is null)
        {
            return;
        }

        SetSegmentSelection(InstalledTabButton, "Installed models", _activeTab == CatalogTab.Installed);
        SetSegmentSelection(BrowseTabButton, "Browse remote registry providers", _activeTab == CatalogTab.Browse);

        var remoteProviders = _catalogService.RemoteCatalogProviders;
        var updateCount = remoteProviders.Count(provider => provider.InstallState == ProviderInstallState.UpdateAvailable);
        var availableCount = remoteProviders.Count(provider => provider.InstallState == ProviderInstallState.Available);
        var badgeCount = updateCount > 0 ? updateCount : availableCount;
        BrowseBadge.IsVisible = badgeCount > 0;
        if (badgeCount > 0)
        {
            BrowseBadgeText.Text = updateCount > 0 ? $"{updateCount}↑" : badgeCount.ToString();
        }

        var wasOffline = OfflineCacheBanner.IsVisible;
        OfflineCacheBanner.IsVisible = _catalogService.IsOfflineCache;
        OfflineCacheBannerText.Text = string.IsNullOrWhiteSpace(_catalogService.RegistryStatusMessage)
            ? "Offline — showing cached providers"
            : _catalogService.RegistryStatusMessage;
        if (_catalogService.IsOfflineCache && !wasOffline)
        {
            WindowMotion.AnimatePanelEnter(OfflineCacheBanner, MotionTokens.PanelEnter, MotionTokens.PanelEnterFromTransform);
        }

#if DEBUG
        if (_catalogService is MockModelCatalogService mockCatalog)
        {
            MockOfflineToggle.IsChecked = mockCatalog.IsOfflineCache;
            MockSimulateUpdateButton.IsEnabled = mockCatalog.InstalledProviders.Any(p =>
                p.Origin == ProviderOrigin.Registry && p.InstallState == ProviderInstallState.Installed);
        }
#endif
    }

    private static void SetSegmentSelection(Button button, string baseName, bool selected)
    {
        button.Classes.Set("selected", selected);
        AutomationProperties.SetName(button, selected ? $"{baseName}, selected" : baseName);
    }

    private void OnInstalledTabClick(object? sender, RoutedEventArgs e) => SwitchTab(CatalogTab.Installed);

    private void OnBrowseTabClick(object? sender, RoutedEventArgs e) => SwitchTab(CatalogTab.Browse);

    private void SwitchTab(CatalogTab tab)
    {
        if (_activeTab == tab)
        {
            return;
        }

        _activeTab = tab;
        UpdateToolbarState();
        RenderCatalog();
        WindowMotion.AnimatePanelEnter(ModelCards, MotionTokens.SectionSwitch, MotionTokens.PanelEnterFromTransform);
    }

    private void OnCatalogFilterKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Left or Key.Right) || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        var nextTab = _activeTab == CatalogTab.Installed ? CatalogTab.Browse : CatalogTab.Installed;
        SwitchTab(nextTab);
        (nextTab == CatalogTab.Installed ? InstalledTabButton : BrowseTabButton).Focus();
        e.Handled = true;
    }

    private void ClearRenderedCards()
    {
        foreach (var (button, handler) in _dynamicClickHandlers)
        {
            button.Click -= handler;
        }

        _dynamicClickHandlers.Clear();
        ModelCards.Children.Clear();
    }

    private void RegisterClick(Button button, EventHandler<RoutedEventArgs> handler)
    {
        button.Click += handler;
        _dynamicClickHandlers.Add((button, handler));
    }

    private void RenderCatalog()
    {
        if (_state is null || _catalogService is null)
        {
            return;
        }

        ClearRenderedCards();

        if (_activeTab == CatalogTab.Browse)
        {
            RenderBrowseCatalog();
        }
        else
        {
            RenderInstalledCatalog();
        }
    }

    private void RenderInstalledCatalog()
    {
        var settings = _state.Settings;
        foreach (var provider in _catalogService.InstalledProviders)
        {
            foreach (var model in provider.Models)
            {
                ModelCards.Children.Add(BuildInstalledModelCard(provider, model, settings));
            }
        }

        if (ModelCards.Children.Count == 0)
        {
            var browseButton = CreateIconActionButton(
                label: "Browse registry",
                iconResourceKey: "IconDownload",
                styleClass: "model-action-outline",
                accessibleName: "Browse remote model registry");
            RegisterClick(browseButton, (_, _) => SwitchTab(CatalogTab.Browse));

            var textStack = new StackPanel
            {
                Spacing = 4,
                Children =
                {
                    new TextBlock
                    {
                        Text = "No models installed yet",
                        FontSize = 16,
                        FontWeight = FontWeight.SemiBold,
                        Classes = { "model-name" }
                    },
                    new TextBlock
                    {
                        Text = "Install a verified provider pack from Browse or add a provider folder under %LocalAppData%\\DeskMate\\providers\\.",
                        FontSize = 13,
                        TextWrapping = TextWrapping.Wrap,
                        Classes = { "model-description" }
                    }
                }
            };

            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 18,
                Children = { textStack, browseButton }
            };
            Grid.SetColumn(browseButton, 1);

            ModelCards.Children.Add(new Border
            {
                Classes = { "model-card" },
                Child = grid
            });
        }
    }

    private Border BuildInstalledModelCard(
        ProviderCatalogEntry provider,
        ModelCatalogEntry model,
        AppSettings settings)
    {
        var modelId = ProviderModelIdentity.Create(provider.Id, model.Id);
        var isDefault = StringComparer.Ordinal.Equals(settings.SelectedModelId, modelId);

        var leftColumn = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        leftColumn.Children.Add(new TextBlock
        {
            Text = model.DisplayName,
            FontSize = 17,
            FontWeight = FontWeight.Bold,
            Classes = { "model-name" }
        });
        leftColumn.Children.Add(new TextBlock
        {
            Text = model.Description,
            FontSize = 13.5,
            TextWrapping = TextWrapping.Wrap,
            Classes = { "model-description" }
        });

        var chips = new WrapPanel
        {
            Orientation = Orientation.Horizontal,
            ItemSpacing = 8,
            LineSpacing = 6,
            Margin = new Thickness(0, 8, 0, 0)
        };
        if (model.Capabilities is { Count: > 0 } declaredCapabilities)
        {
            foreach (var capability in declaredCapabilities)
            {
                chips.Children.Add(CreateBadge(capability));
            }
        }

        if (model.SupportsExtendedThinking)
        {
            var level = isDefault
                ? settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel
                : model.DefaultExtendedThinkingLevel;
            chips.Children.Add(CreateBadge($"Default level: {level}"));
        }

        if (provider.IsUnverifiedLocalPack)
        {
            chips.Children.Add(CreateUnverifiedLocalBadge());
        }

        if (provider.SourceUrl is { } sourceUrl)
        {
            chips.Children.Add(CreateViewSourceButton(provider.DisplayName, sourceUrl));
        }

        leftColumn.Children.Add(chips);

        var rightTopRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 10,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };
        rightTopRow.Children.Add(new TextBlock
        {
            Text = provider.DisplayName,
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "model-provider" }
        });
        if (model.IsRecommended)
        {
            rightTopRow.Children.Add(new Border
            {
                Classes = { "model-recommended-badge" },
                Child = new TextBlock
                {
                    Text = "Recommended",
                    Classes = { "model-recommended-text" }
                }
            });
        }

        var action = new Button
        {
            Content = isDefault ? "Default" : "Set as default",
            Tag = modelId
        };
        AutomationProperties.SetName(
            action,
            isDefault
                ? $"{model.DisplayName} is the current default model; activate to review its settings"
                : $"Set {model.DisplayName} as the default model");
        if (isDefault)
        {
            action.Classes.Add("phase-primary");
            action.Classes.Add("model-action");
            action.Classes.Add("is-default");
        }
        else
        {
            action.Classes.Add("model-action-outline");
        }

        RegisterClick(action, OnSelectModelClick);

        var rightColumn = new Grid
        {
            RowDefinitions = new RowDefinitions("Auto,Auto"),
            RowSpacing = 14,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { rightTopRow, action }
        };
        Grid.SetRow(action, 1);

        if (provider.InstallState == ProviderInstallState.UpdateAvailable ||
            provider.Origin is ProviderOrigin.Registry or ProviderOrigin.External)
        {
            var lifecycleActions = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 6,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            if (provider.InstallState == ProviderInstallState.UpdateAvailable)
            {
                var updateButton = CreateIconActionButton(
                    label: string.IsNullOrWhiteSpace(provider.AvailableVersion) ? "Update" : $"Update · v{provider.AvailableVersion}",
                    iconResourceKey: "IconRefresh",
                    styleClass: "model-action-compact",
                    accessibleName: $"Update {provider.DisplayName}");
                RegisterClick(updateButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.UpdateProviderAsync(provider.Id, token),
                    "Provider updated"));
                lifecycleActions.Children.Add(updateButton);
            }

            if (provider.Origin is ProviderOrigin.Registry or ProviderOrigin.External)
            {
                var removeButton = CreateIconActionButton(
                    label: "Remove",
                    iconResourceKey: "IconTrash",
                    styleClass: "model-action-danger",
                    accessibleName: $"Remove {provider.DisplayName}");
                RegisterClick(removeButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.RemoveProviderAsync(provider.Id, token),
                    "Provider removed",
                    "Stop the active session before removing this provider"));
                lifecycleActions.Children.Add(removeButton);
            }

            rightColumn.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            Grid.SetRow(lifecycleActions, 2);
            rightColumn.Children.Add(lifecycleActions);
        }

        var cardContent = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("*,Auto"),
            ColumnSpacing = 18,
            Children = { leftColumn, rightColumn }
        };
        Grid.SetColumn(rightColumn, 1);

        var card = new Border
        {
            Classes = { "model-card" },
            Child = cardContent
        };
        if (isDefault)
        {
            card.Classes.Add("selected");
        }

        return card;
    }

    private void RenderBrowseCatalog()
    {
        if (_catalogService.RemoteCatalogProviders.Count == 0)
        {
            var emptyText = !_catalogService.IsRegistryConfigured
                ? "Remote registry endpoint is not configured yet. Verified external packs in your local providers folder are still loaded automatically."
                : "No remote providers are currently listed. Check your internet connection or refresh the catalog.";

            ModelCards.Children.Add(new Border
            {
                Classes = { "model-card" },
                Child = new StackPanel
                {
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock
                        {
                            Text = "No remote providers available",
                            FontSize = 16,
                            FontWeight = FontWeight.SemiBold,
                            Classes = { "model-name" }
                        },
                        new TextBlock
                        {
                            Text = emptyText,
                            FontSize = 13,
                            TextWrapping = TextWrapping.Wrap,
                            Classes = { "model-description" }
                        }
                    }
                }
            });
            return;
        }

        foreach (var provider in _catalogService.RemoteCatalogProviders)
        {
            var leftColumn = new StackPanel
            {
                Spacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };

            var headerRow = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 4,
                VerticalAlignment = VerticalAlignment.Center
            };
            headerRow.Children.Add(new TextBlock
            {
                Text = provider.DisplayName,
                FontSize = 17,
                FontWeight = FontWeight.Bold,
                Classes = { "model-name" }
            });
            headerRow.Children.Add(CreateBadge($"v{provider.ManifestVersion}"));
            if (provider.InstallState == ProviderInstallState.UpdateAvailable)
            {
                headerRow.Children.Add(CreateBadge(
                    string.IsNullOrWhiteSpace(provider.AvailableVersion)
                        ? "Update available"
                        : $"Update · v{provider.AvailableVersion}"));
            }
            leftColumn.Children.Add(headerRow);

            leftColumn.Children.Add(new TextBlock
            {
                Text = string.IsNullOrWhiteSpace(provider.Summary)
                    ? $"Modular {provider.ProtocolAdapter} provider from the DeskMate registry."
                    : provider.Summary,
                FontSize = 13.5,
                TextWrapping = TextWrapping.Wrap,
                Classes = { "model-description" }
            });

            var badges = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                ItemSpacing = 8,
                LineSpacing = 6,
                Margin = new Thickness(0, 8, 0, 0)
            };
            var modelCountLabel = provider.Models.Count == 1 ? "1 model" : $"{provider.Models.Count} models";
            badges.Children.Add(CreateBadge(modelCountLabel));
            foreach (var capability in provider.Models
                         .SelectMany(model => model.Capabilities ?? Array.Empty<string>())
                         .Distinct(StringComparer.OrdinalIgnoreCase))
            {
                badges.Children.Add(CreateBadge(capability));
            }

            if (!string.IsNullOrWhiteSpace(provider.TermsUrl))
            {
                badges.Children.Add(CreateBadge("Terms declared"));
            }

            if (provider.IsUnverifiedLocalPack)
            {
                badges.Children.Add(CreateUnverifiedLocalBadge());
            }

            if (provider.SourceUrl is { } sourceUrl)
            {
                badges.Children.Add(CreateViewSourceButton(provider.DisplayName, sourceUrl));
            }

            leftColumn.Children.Add(badges);

            var rightActions = BuildBrowseProviderActions(provider);
            var grid = new Grid
            {
                ColumnDefinitions = new ColumnDefinitions("*,Auto"),
                ColumnSpacing = 18,
                Children = { leftColumn, rightActions }
            };
            Grid.SetColumn(rightActions, 1);

            ModelCards.Children.Add(new Border
            {
                Classes = { "model-card" },
                Child = grid
            });
        }
    }

    private Control BuildBrowseProviderActions(ProviderCatalogEntry provider)
    {
        var panel = new StackPanel
        {
            Spacing = 8,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center
        };

        switch (provider.InstallState)
        {
            case ProviderInstallState.Available:
            {
                var downloadButton = CreateIconActionButton(
                    label: "Download",
                    iconResourceKey: "IconDownload",
                    styleClass: "model-action-outline",
                    accessibleName: $"Download {provider.DisplayName}");
                RegisterClick(downloadButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.InstallProviderAsync(provider.Id, token),
                    "Provider installed"));
                panel.Children.Add(downloadButton);
                break;
            }

            case ProviderInstallState.Downloading:
            {
                var busyButton = new Button
                {
                    Content = "Downloading...",
                    IsEnabled = false,
                    Classes = { "model-action-outline" }
                };
                AutomationProperties.SetName(busyButton, $"Downloading {provider.DisplayName}");
                panel.Children.Add(busyButton);
                break;
            }

            case ProviderInstallState.Installed:
            {
                panel.Children.Add(CreateInstalledPill(provider.DisplayName));
                var removeButton = CreateIconActionButton(
                    label: "Remove",
                    iconResourceKey: "IconTrash",
                    styleClass: "model-action-danger",
                    accessibleName: $"Remove {provider.DisplayName}");
                removeButton.HorizontalAlignment = HorizontalAlignment.Right;
                RegisterClick(removeButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.RemoveProviderAsync(provider.Id, token),
                    "Provider removed",
                    "Stop the active session before removing this provider"));
                panel.Children.Add(removeButton);
                break;
            }

            case ProviderInstallState.UpdateAvailable:
            {
                var updateButton = CreateIconActionButton(
                    label: "Update",
                    iconResourceKey: "IconRefresh",
                    styleClass: "model-action-outline",
                    accessibleName: $"Update {provider.DisplayName}");
                RegisterClick(updateButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.UpdateProviderAsync(provider.Id, token),
                    "Provider updated"));
                panel.Children.Add(updateButton);

                var removeButton = CreateIconActionButton(
                    label: "Remove",
                    iconResourceKey: "IconTrash",
                    styleClass: "model-action-danger",
                    accessibleName: $"Remove {provider.DisplayName}");
                removeButton.HorizontalAlignment = HorizontalAlignment.Right;
                RegisterClick(removeButton, (_, _) => _ = ExecuteCatalogActionAsync(
                    token => _catalogService.RemoveProviderAsync(provider.Id, token),
                    "Provider removed",
                    "Stop the active session before removing this provider"));
                panel.Children.Add(removeButton);
                break;
            }
        }

        return panel;
    }

    private Border CreateInstalledPill(string providerName)
    {
        var icon = new LucideIcon
        {
            Width = 14,
            Height = 14,
            IconData = FindIcon("IconCheck"),
            Foreground = FindBrush("SuccessBrush"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var label = new TextBlock
        {
            Text = "Installed",
            FontSize = 12,
            FontWeight = FontWeight.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
            Classes = { "model-badge-text" }
        };
        var pill = new Border
        {
            Classes = { "model-badge" },
            HorizontalAlignment = HorizontalAlignment.Right,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 6,
                Children = { icon, label }
            }
        };
        AutomationProperties.SetName(pill, $"{providerName} is installed");
        return pill;
    }

    private Button CreateIconActionButton(
        string label,
        string iconResourceKey,
        string styleClass,
        string accessibleName)
    {
        var icon = new LucideIcon
        {
            Width = 14,
            Height = 14,
            IconData = FindIcon(iconResourceKey),
            VerticalAlignment = VerticalAlignment.Center
        };
        var text = new TextBlock
        {
            Text = label,
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = new Button
        {
            Classes = { styleClass },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 7,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Children = { icon, text }
            }
        };
        icon[!ForegroundProperty] = new Binding(nameof(Foreground)) { Source = button };
        text[!TextBlock.ForegroundProperty] = new Binding(nameof(Foreground)) { Source = button };
        AutomationProperties.SetName(button, accessibleName);
        return button;
    }

    private async Task ExecuteCatalogActionAsync(
        Func<CancellationToken, Task<CatalogInstallResult>> operation,
        string successToast)
    {
        CancelPendingCatalogOperation();
        var cts = new CancellationTokenSource();
        _catalogOperationCts = cts;
        try
        {
            var result = await operation(cts.Token);
            if (!cts.IsCancellationRequested)
            {
                var toast = result.Succeeded
                    ? successToast
                    : (string.IsNullOrWhiteSpace(result.ErrorMessage) ? "Provider operation failed." : result.ErrorMessage);
                if (!string.IsNullOrWhiteSpace(toast))
                {
                    (_owner as MainWindow)?.ShowToast(toast);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // View detached or superseded by a newer operation.
        }
        finally
        {
            if (ReferenceEquals(_catalogOperationCts, cts))
            {
                _catalogOperationCts = null;
            }

            cts.Dispose();
        }
    }

    private async Task ExecuteCatalogActionAsync(
        Func<CancellationToken, Task<bool>> operation,
        string successToast,
        string? failureToast = null)
    {
        CancelPendingCatalogOperation();
        var cts = new CancellationTokenSource();
        _catalogOperationCts = cts;
        try
        {
            var succeeded = await operation(cts.Token);
            if (!cts.IsCancellationRequested)
            {
                if (succeeded && !string.IsNullOrWhiteSpace(successToast))
                {
                    (_owner as MainWindow)?.ShowToast(successToast);
                }
                else if (!succeeded && !string.IsNullOrWhiteSpace(failureToast))
                {
                    (_owner as MainWindow)?.ShowToast(failureToast);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // View detached or superseded by a newer operation.
        }
        finally
        {
            if (ReferenceEquals(_catalogOperationCts, cts))
            {
                _catalogOperationCts = null;
            }

            cts.Dispose();
        }
    }

    private async void OnRefreshCatalogClick(object? sender, RoutedEventArgs e)
    {
        RefreshCatalogButton.IsEnabled = false;
        try
        {
            await ExecuteCatalogActionAsync(
                async token =>
                {
                    await _catalogService.RefreshCatalogAsync(token);
                    return false;
                },
                string.Empty);
        }
        finally
        {
            RefreshCatalogButton.IsEnabled = true;
        }
    }

    private void OnMockOfflineToggleClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        if (_catalogService is MockModelCatalogService mockCatalog)
        {
            mockCatalog.SetOfflineCacheMode(MockOfflineToggle.IsChecked == true);
        }
#endif
    }

    private void OnMockSimulateUpdateClick(object? sender, RoutedEventArgs e)
    {
#if DEBUG
        if (_catalogService is MockModelCatalogService mockCatalog)
        {
            var target = mockCatalog.InstalledProviders.FirstOrDefault(p =>
                p.Origin == ProviderOrigin.Registry && p.InstallState == ProviderInstallState.Installed);
            if (target is not null && mockCatalog.SimulateUpdateAvailable(target.Id, "2.0.0"))
            {
                (_owner as MainWindow)?.ShowToast($"Mock update queued for {target.DisplayName}");
            }
        }
#endif
    }

    private static Border CreateBadge(string text) => new()
    {
        Classes = { "model-badge" },
        Child = new TextBlock
        {
            Text = text,
            Classes = { "model-badge-text" }
        }
    };

    private static Border CreateUnverifiedLocalBadge()
    {
        var badge = new Border
        {
            Classes = { "model-badge-unverified" },
            Child = new TextBlock
            {
                Text = "Local · Unverified",
                Classes = { "model-badge-unverified-text" }
            }
        };
        AutomationProperties.SetName(badge, "Local, unverified unsigned adapter pack");
        return badge;
    }

    private Button CreateViewSourceButton(string providerName, Uri sourceUrl)
    {
        var icon = new LucideIcon
        {
            Width = 12,
            Height = 12,
            IconData = FindIcon("IconExternalLink"),
            VerticalAlignment = VerticalAlignment.Center
        };
        var text = new TextBlock
        {
            Text = "View source",
            VerticalAlignment = VerticalAlignment.Center
        };
        var button = new Button
        {
            Classes = { "model-source-link" },
            Content = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 5,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Children = { icon, text }
            }
        };
        icon[!ForegroundProperty] = new Binding(nameof(Foreground)) { Source = button };
        text[!TextBlock.ForegroundProperty] = new Binding(nameof(Foreground)) { Source = button };
        ToolTip.SetTip(button, $"Open public source repository ({sourceUrl})");
        AutomationProperties.SetName(button, $"View source code for {providerName}");
        RegisterClick(button, async (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is { } topLevel)
            {
                _ = await topLevel.Launcher.LaunchUriAsync(sourceUrl);
            }
        });
        return button;
    }

    private async void OnSelectModelClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button action || action.Tag is not string modelId)
        {
            return;
        }

        var model = _state.FindInstalledModel(modelId);
        if (model is null)
        {
            return;
        }

        var mainWindow = _owner as MainWindow;
        var previousModelId = _state.Settings.SelectedModelId;
        var previousLevel = _state.Settings.ExtendedThinkingLevel;

        if (model.SupportsExtendedThinking)
        {
            var currentLevel = StringComparer.Ordinal.Equals(_state.Settings.SelectedModelId, model.QualifiedId)
                ? _state.Settings.ExtendedThinkingLevel ?? model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low
                : model.DefaultExtendedThinkingLevel ?? ExtendedThinkingLevel.Low;
            var chosenLevel = mainWindow is not null
                ? await mainWindow.ShowModalDialogAsync<ExtendedThinkingLevel?>(
                    _ => new ThinkingLevelDialog(currentLevel),
                    suppressedResult: null,
                    returnFocusTo: action)
                : await new ThinkingLevelDialog(currentLevel).ShowDialog<ExtendedThinkingLevel?>(_owner);
            if (chosenLevel is null)
            {
                action.Focus();
                return;
            }

            _state.SelectModelFromModelPage(model.QualifiedId, chosenLevel.Value);
        }
        else
        {
            _state.SelectModelFromModelPage(model.QualifiedId);
        }

        RenderCatalog();
        FocusModelAction(model.QualifiedId);
        if (!StringComparer.Ordinal.Equals(previousModelId, _state.Settings.SelectedModelId) ||
            previousLevel != _state.Settings.ExtendedThinkingLevel)
        {
            mainWindow?.ShowToast("Default model updated");
        }
    }

    private void FocusModelAction(string modelId)
    {
        var match = _dynamicClickHandlers
            .Select(item => item.Button)
            .FirstOrDefault(button => StringComparer.Ordinal.Equals(button.Tag as string, modelId));
        match?.Focus();
    }

    private Geometry? FindIcon(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is Geometry geometry
            ? geometry
            : Avalonia.Application.Current?.TryFindResource(key, ActualThemeVariant, out var appResource) == true && appResource is Geometry appGeometry
                ? appGeometry
                : null;

    private IBrush FindBrush(string key) =>
        this.TryFindResource(key, ActualThemeVariant, out var resource) && resource is IBrush brush
            ? brush
            : Avalonia.Application.Current?.TryFindResource(key, ActualThemeVariant, out var appResource) == true && appResource is IBrush appBrush
                ? appBrush
                : Brushes.Gray;

    private void CancelPendingCatalogOperation() =>
        _catalogOperationCts?.Cancel();
}
