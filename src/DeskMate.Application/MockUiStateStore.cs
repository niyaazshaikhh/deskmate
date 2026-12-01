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
/// In-memory Phase 2/3 state shared by Home, Model, Capture, History, and Settings. It does not persist
/// preferences, register shortcuts, store real credentials, connect to providers, or capture content.
/// </summary>
public sealed class MockUiStateStore
{
    private readonly object _sync = new();
    private readonly Dictionary<string, ConfiguredProviderCredential> _configuredCredentials = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _providerCredentialRevisions = new(StringComparer.Ordinal);
    private AppSettings _settings = AppSettings.Defaults;
    private OverlayPosition? _sessionOverlayPosition;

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

    public IReadOnlyList<ProviderCatalogEntry> Providers => MockModelCatalog.Providers;
    public IReadOnlyList<HistoryRecord> History => HistoryRetention.RetainRecent(MockHistory.Records, MockHistory.SnapshotUtc);

    public IReadOnlyList<ConfiguredProviderCredential> ConfiguredCredentials
    {
        get
        {
            lock (_sync)
            {
                var ordered = new List<ConfiguredProviderCredential>();
                foreach (var provider in MockModelCatalog.Providers)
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
        }

        SessionOverlayPositionChanged?.Invoke(next);
        return true;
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
        lock (_sync)
        {
            return MockModelCatalog.Providers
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
        var provider = MockModelCatalog.Providers.FirstOrDefault(item => StringComparer.Ordinal.Equals(item.Id, providerId))
            ?? throw new ArgumentException("The provider is not in the reviewed mock catalog.", nameof(providerId));

        ConfiguredProviderCredential saved;
        lock (_sync)
        {
            var nextRevision = _providerCredentialRevisions.GetValueOrDefault(provider.Id) + 1;
            _providerCredentialRevisions[provider.Id] = nextRevision;
            saved = new ConfiguredProviderCredential(provider.Id, provider.DisplayName, nextRevision);
            _configuredCredentials[provider.Id] = saved;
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
        var model = MockModelCatalog.FindModel(modelId)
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

    public void SetTheme(AppearanceTheme theme) => Update(settings => settings with { Theme = theme });

    public void SetCloseBehavior(CloseBehavior behavior) => Update(settings => settings with { CloseBehavior = behavior });

    public void SetShortcut(SessionShortcut shortcut) => Update(settings => settings with { Shortcut = shortcut });

    public void SetSessionIconOpacity(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconOpacity = new OpacityPercent(percent) });

    public void SetSessionIconSize(int percent) =>
        UpdateIfChanged(settings => settings with { SessionIconSize = new OverlaySizePercent(percent) });

    public void SetSessionIconColor(OverlayIconColor color) =>
        UpdateIfChanged(settings => settings with { SessionIconColor = color });

    private void Update(Func<AppSettings, AppSettings> update)
    {
        AppSettings updated;
        lock (_sync)
        {
            updated = update(_settings);
            _settings = updated;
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
        }

        SettingsChanged?.Invoke(updated);
    }
}
