using System.Collections.ObjectModel;
using DeskMate.Application.Catalog;
using DeskMate.Domain;

namespace DeskMate.Application;

/// <summary>
/// Non-secret metadata describing a provider credential configured in mock storage.
/// Never stores, exposes, or derives from raw API key characters or length.
/// </summary>
public sealed record ConfiguredProviderCredential(
    string ProviderId,
    string ProviderDisplayName,
    long Revision,
    string MaskedPlaceholder = ConfiguredProviderCredential.FixedMaskPlaceholder,
    string StatusLabel = ConfiguredProviderCredential.DefaultStatusLabel)
{
    public const string FixedMaskPlaceholder = "••••••••";
    public const string DefaultStatusLabel = "Configured · Stored in OS credential store";
}

/// <summary>Pixel coordinates remembered for the floating session overlay within a mock run.</summary>
public readonly record struct OverlayPosition(int X, int Y);

/// <summary>
/// Phase 2/3 UI state shared by Home, Model, Capture, History, and Settings.
/// Persists non-secret preferences and disclosure acknowledgements through the preference store.
/// </summary>
public sealed class MockUiStateStore : IDisposable
{
    private readonly object _sync = new();
    private readonly IUserPreferencesStore _preferencesStore;
    private readonly IModelCatalogService _catalogService;
    private readonly Dictionary<string, ConfiguredProviderCredential> _configuredCredentials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _providerCredentialRevisions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _acknowledgedDisclosureModelIds = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings _settings = AppSettings.Defaults;
    private OverlayPosition? _sessionOverlayPosition;
    private WindowPlacement? _mainWindowPlacement;
    private string? _selectedHistorySessionId;
    private bool _disposed;

    public MockUiStateStore() : this(NullUserPreferencesStore.Instance, null)
    {
    }

    public MockUiStateStore(IUserPreferencesStore preferencesStore) : this(preferencesStore, null)
    {
    }

    public MockUiStateStore(IModelCatalogService catalogService)
        : this(NullUserPreferencesStore.Instance, catalogService)
    {
    }

    public MockUiStateStore(IUserPreferencesStore preferencesStore, IModelCatalogService? catalogService)
    {
        _preferencesStore = preferencesStore ?? throw new ArgumentNullException(nameof(preferencesStore));
        _catalogService = catalogService ?? new MockModelCatalogService(TimeSpan.Zero);
        var persisted = _preferencesStore.Load();
        if (persisted is not null)
        {
            _settings = persisted.Settings;
            _sessionOverlayPosition = persisted.SessionOverlayPosition;
            _mainWindowPlacement = persisted.MainWindowPlacement;
            _acknowledgedDisclosureModelIds.UnionWith(persisted.AcknowledgedDisclosureModelIds);
        }

        _installedModels = BuildInstalledModels(_catalogService.InstalledProviders);
        _settings = EnsureValidSelectedModel(_settings, _catalogService);

        _catalogService.CatalogChanged += OnCatalogServiceChanged;
    }

    public IModelCatalogService CatalogService => _catalogService;

    public AppSettings Settings
    {
        get
        {
            lock (_sync)
            {
                return _settings;
            }
        }
    }

    public OverlayPosition? SessionOverlayPosition
    {
        get
        {
            lock (_sync)
            {
                return _sessionOverlayPosition;
            }
        }
    }

    public WindowPlacement? MainWindowPlacement
    {
        get
        {
            lock (_sync)
            {
                return _mainWindowPlacement;
            }
        }
    }

    private IReadOnlyList<InstalledModelOption> _installedModels = [];

    public IReadOnlyList<ProviderCatalogEntry> Providers => _catalogService.InstalledProviders;

    /// <summary>
    /// Flat, ordered snapshot of every model exposed by currently installed providers.
    /// </summary>
    public IReadOnlyList<InstalledModelOption> InstalledModels => _installedModels;
    public IReadOnlyList<HistoryRecord> History => HistoryRetention.RetainRecent(MockHistory.Records, MockHistory.SnapshotUtc);

    public IReadOnlyList<ConfiguredProviderCredential> ConfiguredCredentials
    {
        get
        {
            var installedProviders = _catalogService.InstalledProviders;
            lock (_sync)
            {
                var ordered = new List<ConfiguredProviderCredential>();
                foreach (var provider in installedProviders)
                {
                    if (_configuredCredentials.TryGetValue(provider.Id, out var entry))
                    {
                        ordered.Add(entry);
                    }
                }

                return ordered;
            }
        }
    }

    public event Action<AppSettings>? SettingsChanged;
    public event Action? CredentialsChanged;
    public event Action<OverlayPosition>? SessionOverlayPositionChanged;
    public event Action<WindowPlacement>? MainWindowPlacementChanged;
    public event Action<string?>? SelectedHistorySessionChanged;
    public event EventHandler? CatalogChanged;

    public ModelCatalogEntry? FindInstalledModel(string? modelId) =>
        string.IsNullOrWhiteSpace(modelId) ? null : _catalogService.FindInstalledModel(modelId);

    public string? SelectedHistorySessionId
    {
        get
        {
            lock (_sync)
            {
                return _selectedHistorySessionId;
            }
        }
    }

    public HistoryRecord? SelectedHistorySession
    {
        get
        {
            string? selectedId;
            lock (_sync)
            {
                selectedId = _selectedHistorySessionId;
            }

            if (string.IsNullOrWhiteSpace(selectedId))
            {
                return null;
            }

            return History.FirstOrDefault(record => StringComparer.Ordinal.Equals(record.Id, selectedId));
        }
    }

    /// <summary>
    /// Selects a retained History record by ID, or clears selection when null, blank, or unknown.
    /// Returns true only when the active selection changed.
    /// </summary>
    public bool SelectHistorySession(string? sessionId)
    {
        var normalized = !string.IsNullOrWhiteSpace(sessionId)
            && History.Any(record => StringComparer.Ordinal.Equals(record.Id, sessionId))
            ? sessionId
            : null;

        lock (_sync)
        {
            if (StringComparer.Ordinal.Equals(_selectedHistorySessionId, normalized))
            {
                return false;
            }

            _selectedHistorySessionId = normalized;
        }

        SelectedHistorySessionChanged?.Invoke(normalized);
        return true;
    }

    /// <summary>
    /// Clears any active History inspector selection so the session list returns to full width.
    /// </summary>
    public bool ClearHistorySelection() => SelectHistorySession(null);

    /// <summary>
    /// Opens the requested History record in the detail inspector, or closes it when already selected.
    /// </summary>
    public bool ToggleHistorySession(string? sessionId)
    {
        if (string.IsNullOrWhiteSpace(sessionId))
        {
            return ClearHistorySelection();
        }

        string? currentId;
        lock (_sync)
        {
            currentId = _selectedHistorySessionId;
        }

        return StringComparer.Ordinal.Equals(currentId, sessionId)
            ? ClearHistorySelection()
            : SelectHistorySession(sessionId);
    }

    /// <summary>
    /// Stores the finalized floating overlay coordinates once after a move completes, returning
    /// false when coordinates match so identical or in-flight updates do not churn listeners.
    /// </summary>
    public bool SetSessionOverlayPosition(int x, int y)
    {
        var next = new OverlayPosition(x, y);
        lock (_sync)
        {
            if (_sessionOverlayPosition == next)
            {
                return false;
            }

            _sessionOverlayPosition = next;
            SavePreferencesLocked();
        }

        SessionOverlayPositionChanged?.Invoke(next);
        return true;
    }

    /// <summary>
    /// Records the normal main-window placement bounds for persistence across runs, returning false
    /// when dimensions are invalid or unchanged.
    /// </summary>
    public bool SetMainWindowPlacement(int x, int y, double width, double height)
    {
        if (!double.IsFinite(width) || !double.IsFinite(height) || width <= 0 || height <= 0)
        {
            return false;
        }

        var next = new WindowPlacement(x, y, Math.Round(width, 2), Math.Round(height, 2));
        lock (_sync)
        {
            if (_mainWindowPlacement == next)
            {
                return false;
            }

            _mainWindowPlacement = next;
            SavePreferencesLocked();
        }

        MainWindowPlacementChanged?.Invoke(next);
        return true;
    }

    public void FlushPreferences() => _preferencesStore.Flush();

    public bool HasAcknowledgedModelDisclosure(string modelId)
    {
        lock (_sync)
        {
            return _acknowledgedDisclosureModelIds.Contains(modelId);
        }
    }

    public void MarkModelDisclosureAcknowledged(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        var model = Providers.SelectMany(provider => provider.Models)
            .FirstOrDefault(candidate => StringComparer.OrdinalIgnoreCase.Equals(candidate.Id, modelId))
            ?? throw new ArgumentException("The model is not in the installed catalog.", nameof(modelId));

        lock (_sync)
        {
            if (_acknowledgedDisclosureModelIds.Add(model.Id))
            {
                SavePreferencesLocked(flush: true);
            }
        }
    }

    public void ClearProviderDisclosureAcknowledgements(string providerId)
    {
        lock (_sync)
        {
            var provider = Providers.FirstOrDefault(candidate =>
                StringComparer.OrdinalIgnoreCase.Equals(candidate.Id, providerId));
            if (provider is null)
            {
                return;
            }

            var countBefore = _acknowledgedDisclosureModelIds.Count;
            _acknowledgedDisclosureModelIds.ExceptWith(provider.Models.Select(model => model.Id));
            if (_acknowledgedDisclosureModelIds.Count != countBefore)
            {
                SavePreferencesLocked(flush: true);
            }
        }
    }

    private void SavePreferencesLocked(bool flush = false)
    {
        _preferencesStore.Save(CreatePersistedStateLocked());
        if (flush)
        {
            _preferencesStore.Flush();
        }
    }

    public bool HasConfiguredCredential(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        lock (_sync)
        {
            return _configuredCredentials.ContainsKey(providerId);
        }
    }

    public ConfiguredProviderCredential? FindConfiguredCredential(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return null;
        }

        lock (_sync)
        {
            return _configuredCredentials.TryGetValue(providerId, out var entry) ? entry : null;
        }
    }

    public long GetProviderCredentialRevision(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return 0;
        }

        lock (_sync)
        {
            return _providerCredentialRevisions.GetValueOrDefault(providerId);
        }
    }

    public IReadOnlyList<ProviderCatalogEntry> GetUnconfiguredProviders()
    {
        var installedProviders = _catalogService.InstalledProviders;
        lock (_sync)
        {
            return installedProviders
                .Where(provider => !_configuredCredentials.ContainsKey(provider.Id))
                .ToArray();
        }
    }

    /// <summary>
    /// Records non-secret configuration metadata for a reviewed catalog provider after mock format
    /// checks pass, leaving unrelated providers untouched and advancing only this provider's revision.
    /// </summary>
    public ConfiguredProviderCredential SaveMockProviderCredential(string providerId)
    {
        var provider = _catalogService.InstalledProviders.FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Id, providerId))
            ?? throw new ArgumentException("The provider is not in the reviewed mock catalog.", nameof(providerId));

        ConfiguredProviderCredential saved;
        lock (_sync)
        {
            var isReplacement = _configuredCredentials.ContainsKey(provider.Id);
            var nextRevision = _providerCredentialRevisions.GetValueOrDefault(provider.Id) + 1;
            _providerCredentialRevisions[provider.Id] = nextRevision;
            saved = new ConfiguredProviderCredential(provider.Id, provider.DisplayName, nextRevision);
            _configuredCredentials[provider.Id] = saved;
            if (isReplacement)
            {
                ClearProviderDisclosureAcknowledgements(provider.Id);
            }
        }

        CredentialsChanged?.Invoke();
        return saved;
    }

    /// <summary>
    /// Removes only the specified provider's local mock credential and advances its revision so any
    /// prior disclosure acknowledgements require re-confirmation on the next session.
    /// </summary>
    public bool RemoveMockProviderCredential(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        bool removed;
        lock (_sync)
        {
            removed = _configuredCredentials.Remove(providerId);
            if (removed)
            {
                _providerCredentialRevisions[providerId] = _providerCredentialRevisions.GetValueOrDefault(providerId) + 1;
                ClearProviderDisclosureAcknowledgements(providerId);
            }
        }

        if (removed)
        {
            CredentialsChanged?.Invoke();
        }

        return removed;
    }

    public void SelectModelFromModelPage(string modelId, ExtendedThinkingLevel? thinkingLevel = null) =>
        SetDefaultModelFromSettings(modelId, thinkingLevel);

    public void SetDefaultModelFromSettings(string modelId, ExtendedThinkingLevel? thinkingLevel = null)
    {
        var model = _catalogService.FindInstalledModel(modelId)
            ?? throw new ArgumentException("The model is not in the deterministic mock catalog.", nameof(modelId));

        if (thinkingLevel is not null && !model.SupportedExtendedThinkingLevels.Contains(thinkingLevel.Value))
        {
            throw new ArgumentException("The selected model does not support that thinking level.", nameof(thinkingLevel));
        }

        Update(settings =>
        {
            var chosenLevel = model.SupportsExtendedThinking
                ? thinkingLevel ?? (StringComparer.Ordinal.Equals(settings.SelectedModelId, model.Id)
                    ? settings.ExtendedThinkingLevel
                    : model.DefaultExtendedThinkingLevel)
                : null;

            return settings with { SelectedModelId = model.Id, ExtendedThinkingLevel = chosenLevel };
        });
    }

    public void SelectCaptureSourceFromCapturePage(CaptureSource source) =>
        SetDefaultCaptureSourceFromSettings(source);

    public void SetDefaultCaptureSourceFromSettings(CaptureSource source) =>
        Update(settings => settings with { CaptureSource = source });

    public void SetFocusSharedWindowOnStart(bool value) =>
        UpdateIfChanged(settings => settings with { FocusSharedWindowOnStart = value });

    public void SetTheme(AppearanceTheme theme) => Update(settings => settings with { Theme = theme });

    public void SetCloseBehavior(CloseBehavior behavior) => Update(settings => settings with { CloseBehavior = behavior });

    public void SetShortcut(SessionShortcut shortcut) => Update(settings => settings with { Shortcut = shortcut });

    public void SetSessionIconOpacity(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconOpacity = new OpacityPercent(percent) });

    public void SetSessionIconSize(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconSize = new OverlaySizePercent(percent) });

    public void SetSessionIconColor(OverlayIconColor color) =>
        UpdateIfChanged(settings => settings with { SessionIconColor = color });

    /// <summary>
    /// Returns effective non-secret options for <paramref name="modelId"/> by merging
    /// manifest <see cref="ModelCatalogEntry.SettingDefinitions"/> defaults with persisted user overrides.
    /// </summary>
    public IReadOnlyDictionary<string, string> GetModelOptions(string? modelId)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            return ReadOnlyDictionary<string, string>.Empty;
        }

        var trimmedId = modelId.Trim();
        var model = _catalogService.FindInstalledModel(trimmedId);
        var effective = new Dictionary<string, string>(StringComparer.Ordinal);

        if (model?.SettingDefinitions is { Count: > 0 } definitions)
        {
            foreach (var definition in definitions)
            {
                if (!string.IsNullOrWhiteSpace(definition.Key) &&
                    !ModelOptionSecurity.IsForbiddenSecretKey(definition.Key))
                {
                    effective[definition.Key] = definition.DefaultValue ?? string.Empty;
                }
            }
        }

        lock (_sync)
        {
            if (_settings.ModelOptions is not null &&
                _settings.ModelOptions.TryGetValue(trimmedId, out var overrides))
            {
                foreach (var (key, value) in overrides)
                {
                    if (!string.IsNullOrWhiteSpace(key) &&
                        !ModelOptionSecurity.IsForbiddenSecretKey(key) &&
                        value is not null)
                    {
                        effective[key] = value;
                    }
                }
            }
        }

        return new ReadOnlyDictionary<string, string>(effective);
    }

    /// <summary>
    /// Sets or clears a non-secret model runtime option (for example <c>voiceName</c>) and persists cleanly.
    /// Rejects secret-like keys and preserves options across model switches.
    /// </summary>
    public void SetModelOption(string modelId, string key, string? value)
    {
        if (string.IsNullOrWhiteSpace(modelId))
        {
            throw new ArgumentException("Model ID is required.", nameof(modelId));
        }

        if (string.IsNullOrWhiteSpace(key))
        {
            throw new ArgumentException("Option key is required.", nameof(key));
        }

        var trimmedModelId = modelId.Trim();
        var trimmedKey = key.Trim();
        ModelOptionSecurity.ThrowIfForbiddenSecretKey(trimmedKey, nameof(key));

        var model = _catalogService.FindInstalledModel(trimmedModelId)
            ?? throw new ArgumentException("The model is not in the installed catalog.", nameof(modelId));

        string? normalizedValue = value is null ? null : value.Trim();
        if (!string.IsNullOrEmpty(normalizedValue) &&
            model.SettingDefinitions?.FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Key, trimmedKey)) is { } definition)
        {
            if (definition.Kind == ModelSettingKind.Choice &&
                definition.AllowedValues is { Count: > 0 } allowed &&
                !allowed.Contains(normalizedValue, StringComparer.Ordinal))
            {
                throw new ArgumentException(
                    $"Value '{normalizedValue}' is not valid for option '{trimmedKey}'.",
                    nameof(value));
            }

            if (definition.Kind == ModelSettingKind.Boolean)
            {
                if (!bool.TryParse(normalizedValue, out var parsedBool))
                {
                    throw new ArgumentException(
                        $"Option '{trimmedKey}' requires a boolean value ('true' or 'false').",
                        nameof(value));
                }

                normalizedValue = parsedBool ? "true" : "false";
            }
        }

        UpdateIfChanged(settings =>
        {
            var nextModels = settings.ModelOptions is null
                ? new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
                : settings.ModelOptions.ToDictionary(
                    pair => pair.Key,
                    pair => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(pair.Value, StringComparer.Ordinal),
                    StringComparer.Ordinal);

            var existingModelOptions = nextModels.TryGetValue(trimmedModelId, out var currentEntries)
                ? new Dictionary<string, string>(currentEntries, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);

            if (string.IsNullOrEmpty(normalizedValue))
            {
                if (!existingModelOptions.Remove(trimmedKey))
                {
                    return settings;
                }
            }
            else
            {
                if (existingModelOptions.TryGetValue(trimmedKey, out var existingVal) &&
                    StringComparer.Ordinal.Equals(existingVal, normalizedValue))
                {
                    return settings;
                }

                existingModelOptions[trimmedKey] = normalizedValue;
            }

            if (existingModelOptions.Count == 0)
            {
                nextModels.Remove(trimmedModelId);
            }
            else
            {
                nextModels[trimmedModelId] = new ReadOnlyDictionary<string, string>(existingModelOptions);
            }

            return settings with
            {
                ModelOptions = nextModels.Count == 0
                    ? null
                    : new ReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>(nextModels)
            };
        });
    }

    private void Update(Func<AppSettings, AppSettings> update)
    {
        AppSettings updated;
        lock (_sync)
        {
            updated = update(_settings);
            if (_settings != updated)
            {
                _settings = updated;
                SavePreferencesLocked();
            }
        }

        SettingsChanged?.Invoke(updated);
    }

    private void UpdateIfChanged(Func<AppSettings, AppSettings> update)
    {
        AppSettings updated;
        lock (_sync)
        {
            updated = update(_settings);
            if (_settings == updated)
            {
                return;
            }

            _settings = updated;
            SavePreferencesLocked();
        }

        SettingsChanged?.Invoke(updated);
    }

    private PersistedUserState CreatePersistedStateLocked() =>
        new()
        {
            SchemaVersion = PersistedUserState.CurrentSchemaVersion,
            Settings = _settings,
            SessionOverlayPosition = _sessionOverlayPosition,
            MainWindowPlacement = _mainWindowPlacement,
            AcknowledgedDisclosureModelIds = _acknowledgedDisclosureModelIds
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToArray()
        };

    private static IReadOnlyList<InstalledModelOption> BuildInstalledModels(
        IReadOnlyList<ProviderCatalogEntry> installedProviders) =>
        installedProviders
            .SelectMany(provider => provider.Models.Select(model => new InstalledModelOption(provider, model)))
            .ToArray();

    private static AppSettings EnsureValidSelectedModel(
        AppSettings current,
        IModelCatalogService catalogService)
    {
        if (!string.IsNullOrWhiteSpace(current.SelectedModelId) &&
            catalogService.FindInstalledModel(current.SelectedModelId) is { } installedModel)
        {
            if (!installedModel.SupportsExtendedThinking)
            {
                return current.ExtendedThinkingLevel is null
                    ? current
                    : current with { ExtendedThinkingLevel = null };
            }

            if (current.ExtendedThinkingLevel is { } level &&
                installedModel.SupportedExtendedThinkingLevels.Contains(level))
            {
                return current;
            }

            return current with { ExtendedThinkingLevel = installedModel.DefaultExtendedThinkingLevel };
        }

        return BuildFallbackSettings(current, catalogService.InstalledProviders);
    }

    private static AppSettings BuildFallbackSettings(AppSettings current, IReadOnlyList<ProviderCatalogEntry> installedProviders)
    {
        var fallbackModel = installedProviders
            .SelectMany(provider => provider.Models)
            .FirstOrDefault();
        var fallbackLevel = fallbackModel is { SupportsExtendedThinking: true }
            ? fallbackModel.DefaultExtendedThinkingLevel
            : null;

        return current with
        {
            SelectedModelId = fallbackModel?.Id,
            ExtendedThinkingLevel = fallbackLevel
        };
    }

    private void OnCatalogServiceChanged(object? sender, EventArgs e)
    {
        AppSettings? updatedSettings = null;

        var installedProviders = _catalogService.InstalledProviders;
        var updatedInstalledModels = BuildInstalledModels(installedProviders);

        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _installedModels = updatedInstalledModels;
            var normalized = EnsureValidSelectedModel(_settings, _catalogService);
            if (normalized != _settings)
            {
                updatedSettings = normalized;
                _settings = normalized;
                SavePreferencesLocked();
            }
        }

        if (updatedSettings is not null)
        {
            SettingsChanged?.Invoke(updatedSettings);
        }

        CatalogChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        _catalogService.CatalogChanged -= OnCatalogServiceChanged;
    }
}

/// <summary>
/// Flattened view model pairing an installed provider with one of its installed models.
/// </summary>
public sealed record InstalledModelOption(
    ProviderCatalogEntry Provider,
    ModelCatalogEntry Model)
{
    public string Id => Model.Id;
    public string DisplayName => Model.DisplayName;
    public string ProviderId => Provider.Id;
    public string ProviderName => Provider.DisplayName;
    public override string ToString() => DisplayName;
}
