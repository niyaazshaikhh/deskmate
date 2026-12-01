using DeskMate.Domain;

namespace DeskMate.Application;

/// <summary>
/// In-memory Phase 2 state shared by Model, Capture, and Settings. It does not persist preferences,
/// register shortcuts, connect to providers, or capture content.
/// </summary>
public sealed class MockUiStateStore
{
    private readonly object _sync = new();
    private AppSettings _settings = AppSettings.Defaults;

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

    public IReadOnlyList<ProviderCatalogEntry> Providers => MockModelCatalog.Providers;
    public IReadOnlyList<HistoryRecord> History => HistoryRetention.RetainRecent(MockHistory.Records, MockHistory.SnapshotUtc);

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

    public event Action<AppSettings>? SettingsChanged;

    public void SetSessionIconOpacity(int percent) =>
        Update(settings => settings with { SessionIconOpacity = new OpacityPercent(percent) });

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
}
