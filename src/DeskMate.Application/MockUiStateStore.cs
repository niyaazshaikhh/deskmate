using System.Collections.ObjectModel;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Domain;

namespace DeskMate.Application;

/// <summary>
/// Non-secret metadata describing a locally configured provider credential.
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
    public const string DefaultStatusLabel = "Configured (preview · in-memory only)";
    public const string WindowsStatusLabel = "Configured · Stored in Windows Credential Manager";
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
    private readonly ICredentialVault _credentialVault;
    private readonly IHistoryRepository _historyRepository;
    private readonly HashSet<string> _configuredCredentialKeys = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _providerCredentialRevisions = new(StringComparer.Ordinal);
    private readonly HashSet<string> _acknowledgedDisclosureModelIds = new(StringComparer.OrdinalIgnoreCase);
    private AppSettings _settings = AppSettings.Defaults;
    private OverlayPosition? _sessionOverlayPosition;
    private WindowPlacement? _mainWindowPlacement;
    private string? _selectedHistorySessionId;
    private IReadOnlyList<HistoryRecord> _historyRecords = [];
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

    public MockUiStateStore(IUserPreferencesStore preferencesStore, IModelCatalogService? catalogService,
        ICredentialVault? credentialVault = null, IHistoryRepository? historyRepository = null,
        TimeProvider? historyClock = null)
    {
        _preferencesStore = preferencesStore ?? throw new ArgumentNullException(nameof(preferencesStore));
        _catalogService = catalogService ?? new MockModelCatalogService(TimeSpan.Zero);
        _historyRepository = historyRepository ?? new InMemoryHistoryRepository();
        try
        {
            _historyRecords = _historyRepository.LoadRecent((historyClock ?? TimeProvider.System).GetUtcNow());
            HistoryPersistenceWarning = _historyRepository.LastWarning;
        }
        catch (HistoryStorageException error)
        {
            HistoryPersistenceWarning = error.Message;
        }

        _credentialVault = credentialVault ?? new InMemoryCredentialVault();
        foreach (var key in _credentialVault.ListStoredCredentialKeys())
        {
            _configuredCredentialKeys.Add(key);
            _providerCredentialRevisions[key] = 1;
        }

        var persisted = _preferencesStore.Load();
        if (persisted is not null)
        {
            _settings = persisted.Settings with
            {
                ModelOptions = ModelOptionSecurity.SanitizeModelOptions(persisted.Settings.ModelOptions, _catalogService.FindInstalledModel)
            };
            _sessionOverlayPosition = persisted.SessionOverlayPosition;
            _mainWindowPlacement = persisted.MainWindowPlacement;
            _acknowledgedDisclosureModelIds.UnionWith(PersistedUserState.ResolveAcknowledgements(
                persisted.AcknowledgedDisclosureModelIds, _catalogService.FindInstalledModel));
        }

        _installedModels = BuildInstalledModels(_catalogService.InstalledProviders);
        _settings = EnsureValidSelectedModel(_settings, _catalogService);

        _catalogService.CatalogChanged += OnCatalogServiceChanged;
        _preferencesStore.AutomaticWriteFailed += OnAutomaticPreferencesWriteFailed;
    }

    public IModelCatalogService CatalogService => _catalogService;
    public bool UsesOsCredentialVault => _credentialVault.IsOsBacked;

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
    public IReadOnlyList<HistoryRecord> HistoryRecords
    {
        get
        {
            lock (_sync)
            {
                return _historyRecords;
            }
        }
    }

    public string? HistoryPersistenceWarning { get; }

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
                    if (_configuredCredentialKeys.Contains(provider.Id))
                    {
                        ordered.Add(CreateCredentialMetadataLocked(provider));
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
    public event Action? HistoryChanged;
    public event Action<string>? HistoryPersistenceFailed;
    public event EventHandler? CatalogChanged;
    public event Action? PersistenceError;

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
            lock (_sync)
            {
                return _historyRecords.FirstOrDefault(record => StringComparer.Ordinal.Equals(record.Id, _selectedHistorySessionId));
            }
        }
    }

    /// <summary>
    /// Selects a retained History record by ID, or clears selection when null, blank, or unknown.
    /// Returns true only when the active selection changed.
    /// </summary>
    public bool SelectHistorySession(string? sessionId)
    {
        string? normalized;
        lock (_sync)
        {
            normalized = _historyRecords.Any(record => StringComparer.Ordinal.Equals(record.Id, sessionId)) ? sessionId : null;
            if (StringComparer.Ordinal.Equals(_selectedHistorySessionId, normalized))
            {
                return false;
            }

            _selectedHistorySessionId = normalized;
        }

        SelectedHistorySessionChanged?.Invoke(normalized);
        return true;
    }

    public bool RecordCompletedSession(HistoryRecord record, DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        string? warning;
        bool saved;
        bool selectionCleared = false;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            saved = _historyRepository.TrySaveSession(record, nowUtc, out warning);
            if (saved)
            {
                warning = _historyRepository.LastWarning;
                var retained = warning is null
                    ? _historyRecords.Where(item => item.EndedAtUtc >= cutoff && !StringComparer.Ordinal.Equals(item.Id, record.Id))
                    : Enumerable.Empty<HistoryRecord>();
                if (record.EndedAtUtc >= cutoff)
                {
                    retained = retained.Append(record with { Events = Array.AsReadOnly(record.Events.ToArray()) });
                }

                _historyRecords = Array.AsReadOnly(HistoryRetention.OrderNewestFirst(retained).ToArray());
                selectionCleared = ClearMissingHistorySelectionLocked();
            }
        }

        NotifyHistoryUpdate(saved, selectionCleared, warning);
        return saved;
    }

    public void PruneHistory(DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        string? warning;
        bool historyChanged;
        bool selectionCleared;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            bool recovered = false;
            try
            {
                _historyRepository.PruneExpired(nowUtc);
                warning = _historyRepository.LastWarning;
                recovered = warning is not null;
            }
            catch (HistoryStorageException error)
            {
                warning = error.Message;
            }

            historyChanged = _historyRecords.Any(item => recovered || item.EndedAtUtc < cutoff);
            if (historyChanged)
            {
                _historyRecords = recovered
                    ? []
                    : Array.AsReadOnly(_historyRecords.Where(item => item.EndedAtUtc >= cutoff).ToArray());
            }

            selectionCleared = ClearMissingHistorySelectionLocked();
        }

        NotifyHistoryUpdate(historyChanged, selectionCleared, warning);
    }

    private bool ClearMissingHistorySelectionLocked()
    {
        if (_selectedHistorySessionId is null ||
            _historyRecords.Any(item => StringComparer.Ordinal.Equals(item.Id, _selectedHistorySessionId)))
        {
            return false;
        }

        _selectedHistorySessionId = null;
        return true;
    }

    private void NotifyHistoryUpdate(bool historyChanged, bool selectionCleared, string? warning)
    {
        if (historyChanged)
        {
            HistoryChanged?.Invoke();
        }

        if (selectionCleared)
        {
            SelectedHistorySessionChanged?.Invoke(null);
        }

        if (warning is not null)
        {
            HistoryPersistenceFailed?.Invoke(warning);
        }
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

    public bool FlushPreferences()
    {
        var succeeded = _preferencesStore.Flush();
        if (!succeeded)
        {
            PersistenceError?.Invoke();
        }

        return succeeded;
    }

    private void OnAutomaticPreferencesWriteFailed() => PersistenceError?.Invoke();

    public bool HasAcknowledgedModelDisclosure(string modelId)
    {
        lock (_sync)
        {
            var model = FindInstalledModel(modelId);
            return model is { ProviderId: not null } && _acknowledgedDisclosureModelIds.Contains(model.QualifiedId);
        }
    }

    public void MarkModelDisclosureAcknowledged(string modelId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        lock (_sync)
        {
            if (FindInstalledModel(modelId) is not { ProviderId: not null } model)
            {
                throw new ArgumentException("The model must identify a unique installed provider and model.", nameof(modelId));
            }

            if (!_acknowledgedDisclosureModelIds.Add(model.QualifiedId))
            {
                return;
            }

            SavePreferencesLocked();
        }

        FlushPreferences();
    }

    public void ClearProviderDisclosureAcknowledgements(string providerId)
    {
        lock (_sync)
        {
            var provider = Providers.FirstOrDefault(candidate =>
                StringComparer.OrdinalIgnoreCase.Equals(candidate.Id, providerId));
            if (provider is null || !ClearProviderDisclosureAcknowledgementsLocked(provider))
            {
                return;
            }
        }

        FlushPreferences();
    }

    private bool ClearProviderDisclosureAcknowledgementsLocked(ProviderCatalogEntry provider)
    {
        var countBefore = _acknowledgedDisclosureModelIds.Count;
        var providerPrefix = provider.Id + "/";
        _acknowledgedDisclosureModelIds.RemoveWhere(id => id.StartsWith(providerPrefix, StringComparison.OrdinalIgnoreCase));
        if (_acknowledgedDisclosureModelIds.Count == countBefore)
        {
            return false;
        }

        SavePreferencesLocked();
        return true;
    }

    private void SavePreferencesLocked() => _preferencesStore.Save(CreatePersistedStateLocked());

    public bool HasConfiguredCredential(string? providerId)
    {
        if (string.IsNullOrWhiteSpace(providerId))
        {
            return false;
        }

        lock (_sync)
        {
            return _configuredCredentialKeys.Contains(providerId);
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
            var provider = FindCredentialProvider(providerId);
            return provider is not null && _configuredCredentialKeys.Contains(providerId)
                ? CreateCredentialMetadataLocked(provider)
                : null;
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
                .Where(provider => !_configuredCredentialKeys.Contains(provider.Id))
                .ToArray();
        }
    }

    public bool SaveProviderCredential(string providerId, string secret, out string? errorMessage)
    {
        bool acknowledgementChanged;
        lock (_sync)
        {
            var provider = FindCredentialProvider(providerId);
            if (provider is null)
            {
                errorMessage = "Choose an installed provider before continuing.";
                return false;
            }

            if (!_credentialVault.TrySaveSecret(provider.Id, secret, out errorMessage))
            {
                return false;
            }

            _configuredCredentialKeys.Add(provider.Id);
            _providerCredentialRevisions[provider.Id] = _providerCredentialRevisions.GetValueOrDefault(provider.Id) + 1;
            acknowledgementChanged = ClearProviderDisclosureAcknowledgementsLocked(provider);
        }

        if (acknowledgementChanged)
        {
            FlushPreferences();
        }

        CredentialsChanged?.Invoke();
        return true;
    }

    public bool RemoveProviderCredential(string providerId, out string? errorMessage)
    {
        bool acknowledgementChanged;
        lock (_sync)
        {
            var provider = FindCredentialProvider(providerId);
            if (provider is null)
            {
                errorMessage = "Choose an installed provider before continuing.";
                return false;
            }

            if (!_credentialVault.TryDeleteSecret(provider.Id, out errorMessage) &&
                (errorMessage is not null || !_configuredCredentialKeys.Contains(provider.Id)))
            {
                return false;
            }

            _configuredCredentialKeys.Remove(provider.Id);
            _providerCredentialRevisions[provider.Id] = _providerCredentialRevisions.GetValueOrDefault(provider.Id) + 1;
            acknowledgementChanged = ClearProviderDisclosureAcknowledgementsLocked(provider);
        }

        if (acknowledgementChanged)
        {
            FlushPreferences();
        }

        CredentialsChanged?.Invoke();
        return true;
    }

    public bool TryGetProviderSecret(string providerId, out string? secret)
    {
        lock (_sync)
        {
            secret = null;
            return FindCredentialProvider(providerId) is not null && _credentialVault.TryGetSecret(providerId, out secret);
        }
    }

    private ProviderCatalogEntry? FindCredentialProvider(string providerId) =>
        Providers.FirstOrDefault(provider => StringComparer.Ordinal.Equals(provider.Id, providerId));

    private ConfiguredProviderCredential CreateCredentialMetadataLocked(ProviderCatalogEntry provider) =>
        new(provider.Id, provider.DisplayName, _providerCredentialRevisions[provider.Id],
            StatusLabel: UsesOsCredentialVault ? ConfiguredProviderCredential.WindowsStatusLabel : ConfiguredProviderCredential.DefaultStatusLabel);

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
                ? thinkingLevel ?? (StringComparer.Ordinal.Equals(settings.SelectedModelId, model.QualifiedId)
                    ? settings.ExtendedThinkingLevel
                    : model.DefaultExtendedThinkingLevel)
                : null;

            return settings with { SelectedModelId = model.QualifiedId, ExtendedThinkingLevel = chosenLevel };
        });
    }

    public void SelectCaptureSourceFromCapturePage(CaptureSource source) =>
        SetDefaultCaptureSourceFromSettings(source);

    public void SetDefaultCaptureSourceFromSettings(CaptureSource source) =>
        Update(settings => settings with { CaptureSource = source });

    public void SetFocusSharedWindowOnStart(bool value) =>
        UpdateIfChanged(settings => settings with { FocusSharedWindowOnStart = value });

    public void SetDefaultMicrophoneOn(bool enabled) =>
        UpdateIfChanged(settings => settings with { DefaultMicrophoneOn = enabled });

    public void SetTheme(AppearanceTheme theme) => Update(settings => settings with { Theme = theme });

    public void SetCloseBehavior(CloseBehavior behavior) => Update(settings => settings with { CloseBehavior = behavior });

    public void SetShortcut(SessionShortcut shortcut) => Update(settings => settings with { Shortcut = shortcut });

    public void SetSessionIconOpacity(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconOpacity = new OpacityPercent(percent) });

    public void SetSessionIconSize(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconSize = new OverlaySizePercent(percent) });

    public void SetSessionIconColor(OverlayIconColor color) =>
        UpdateIfChanged(settings => settings with { SessionIconColor = color });

    public void SetAllowUnsignedLocalPacks(bool allow)
    {
        UpdateIfChanged(settings => settings with { AllowUnsignedLocalPacks = allow });
        _ = _catalogService.RefreshLocalPacksAsync();
    }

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
                model is not null && _settings.ModelOptions.TryGetValue(model.QualifiedId, out var overrides))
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

        var model = _catalogService.FindInstalledModel(modelId.Trim())
            ?? throw new ArgumentException("The model is not in the installed catalog.", nameof(modelId));

        var definition = ModelOptionSecurity.FindDefinition(model, key)
            ?? throw new ArgumentException("The option must be a declared non-secret setting.", nameof(key));
        if (!ModelOptionSecurity.TryNormalizeValue(definition, value, out var normalizedValue))
        {
            throw new ArgumentException("The value does not satisfy the setting definition.", nameof(value));
        }

        UpdateIfChanged(settings =>
        {
            var nextModels = settings.ModelOptions is null
                ? new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal)
                : settings.ModelOptions.ToDictionary(
                    pair => pair.Key,
                    pair => pair.Value,
                    StringComparer.Ordinal);

            var existingModelOptions = nextModels.TryGetValue(model.QualifiedId, out var currentEntries)
                ? new Dictionary<string, string>(currentEntries, StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);

            if (normalizedValue is null)
            {
                if (!existingModelOptions.Remove(definition.Key))
                {
                    return settings;
                }
            }
            else
            {
                if (existingModelOptions.TryGetValue(definition.Key, out var existingVal) &&
                    StringComparer.Ordinal.Equals(existingVal, normalizedValue))
                {
                    return settings;
                }

                if ((currentEntries is null && nextModels.Count == ModelOptionSecurity.MaxModelBuckets) ||
                    (!existingModelOptions.ContainsKey(definition.Key) && existingModelOptions.Count == ModelOptionSecurity.MaxOptionsPerModel))
                {
                    throw new InvalidOperationException("The saved model option limit was reached.");
                }

                existingModelOptions[definition.Key] = normalizedValue;
            }

            if (existingModelOptions.Count == 0)
            {
                nextModels.Remove(model.QualifiedId);
            }
            else
            {
                nextModels[model.QualifiedId] = new ReadOnlyDictionary<string, string>(existingModelOptions);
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
            if (!StringComparer.Ordinal.Equals(current.SelectedModelId, installedModel.QualifiedId))
            {
                current = current with { SelectedModelId = installedModel.QualifiedId };
            }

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
        var fallbackModel = BuildInstalledModels(installedProviders)
            .FirstOrDefault();
        var fallbackLevel = fallbackModel?.Model is { SupportsExtendedThinking: true } model
            ? model.DefaultExtendedThinkingLevel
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
            var removedAcknowledgements = _acknowledgedDisclosureModelIds.RemoveWhere(id =>
                _catalogService.FindInstalledModel(id) is null);
            var normalized = EnsureValidSelectedModel(_settings, _catalogService);
            if (normalized.ModelOptions is { } previous)
            {
                var sanitized = ModelOptionSecurity.SanitizeModelOptions(previous, _catalogService.FindInstalledModel);
                if (sanitized is null || sanitized.Count != previous.Count ||
                    sanitized.Any(pair => !previous.TryGetValue(pair.Key, out var entries) || !entries.SequenceEqual(pair.Value)))
                {
                    normalized = normalized with { ModelOptions = sanitized };
                }
            }

            if (normalized != _settings)
            {
                updatedSettings = normalized;
                _settings = normalized;
            }

            if (updatedSettings is not null || removedAcknowledgements > 0)
            {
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
        _preferencesStore.AutomaticWriteFailed -= OnAutomaticPreferencesWriteFailed;
        _historyRepository.Dispose();
    }
}

/// <summary>
/// Flattened view model pairing an installed provider with one of its installed models.
/// </summary>
public sealed record InstalledModelOption(
    ProviderCatalogEntry Provider,
    ModelCatalogEntry Model)
{
    public string Id => ProviderModelIdentity.Create(Provider.Id, Model.Id);
    public string DisplayName => Model.DisplayName;
    public string ProviderId => Provider.Id;
    public string ProviderName => Provider.DisplayName;
    public override string ToString() => DisplayName;
}
