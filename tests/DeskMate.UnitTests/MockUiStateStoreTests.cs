using DeskMate.Application;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class MockUiStateStoreTests
{
    [Fact]
    public void Defaults_AreSharedAndSelectFirstInstalledModelByDefault()
    {
        var store = new MockUiStateStore();

        Assert.Equal("example-provider-a/example-a-guided", store.Settings.SelectedModelId);
        Assert.Equal(ExtendedThinkingLevel.Low, store.Settings.ExtendedThinkingLevel);
        Assert.Contains(store.InstalledModels, item => item.Id == "example-provider-a/example-a-guided");
        Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
        Assert.Equal(AppearanceTheme.System, store.Settings.Theme);
        Assert.Equal(CloseBehavior.HideToTray, store.Settings.CloseBehavior);
        Assert.Equal(new SessionShortcut('G'), store.Settings.Shortcut);
        Assert.Equal(100, store.Settings.SessionIconOpacity.Value);
        Assert.Equal(100, store.Settings.SessionIconSize.Value);
        Assert.Equal(OverlayIconColor.White, store.Settings.SessionIconColor);
    }

    [Fact]
    public void ModelAndSettingsEntryPointsShareTheSameSelection()
    {
        var store = new MockUiStateStore();

        store.SelectModelFromModelPage("example-a-guided");
        Assert.Equal("example-provider-a/example-a-guided", store.Settings.SelectedModelId);
        Assert.Equal(ExtendedThinkingLevel.Low, store.Settings.ExtendedThinkingLevel);

        store.SetDefaultModelFromSettings("example-b-guided");
        Assert.Equal("example-provider-b/example-b-guided", store.Settings.SelectedModelId);
        Assert.Null(store.Settings.ExtendedThinkingLevel);
    }

    [Fact]
    public void CaptureAndSettingsEntryPointsShareTheSameSelection()
    {
        var store = new MockUiStateStore();

        store.SelectCaptureSourceFromCapturePage(CaptureSource.FullScreen);
        Assert.Equal(CaptureSource.FullScreen, store.Settings.CaptureSource);

        store.SetDefaultCaptureSourceFromSettings(CaptureSource.Window);
        Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
    }

    [Theory]
    [InlineData(-1, 10)]
    [InlineData(0, 10)]
    [InlineData(10, 10)]
    [InlineData(56, 56)]
    [InlineData(100, 100)]
    [InlineData(101, 100)]
    [InlineData(500, 100)]
    public void SessionIconOpacity_IsClampedToTenThroughOneHundred(int input, int expected)
    {
        var store = new MockUiStateStore();

        store.SetSessionIconOpacity(input);

        Assert.Equal(expected, store.Settings.SessionIconOpacity.Value);
    }

    [Fact]
    public void MockCatalog_IsFictionalAndDeclaresThinkingCapabilitiesPerModel()
    {
        var models = MockModelCatalog.Models;
        var adjustable = Assert.Single(models, model => model.Id == "example-a-guided");
        var fixedProfile = Assert.Single(models, model => model.Id == "example-b-guided");

        Assert.Equal(2, MockModelCatalog.Providers.Count);
        Assert.Equal("Example Provider A", MockModelCatalog.Providers[0].DisplayName);
        Assert.Equal("Example Provider B", MockModelCatalog.Providers[1].DisplayName);
        Assert.Equal([ExtendedThinkingLevel.Low, ExtendedThinkingLevel.Medium, ExtendedThinkingLevel.High], adjustable.SupportedExtendedThinkingLevels);
        Assert.Equal(ExtendedThinkingLevel.Low, adjustable.DefaultExtendedThinkingLevel);
        Assert.Empty(fixedProfile.SupportedExtendedThinkingLevels);
        Assert.Null(fixedProfile.DefaultExtendedThinkingLevel);
    }

    [Fact]
    public void ModelThinkingChoice_IsPreservedWhenTheSameModelIsSelectedFromSettings()
    {
        var store = new MockUiStateStore();
        store.SelectModelFromModelPage("example-a-guided", ExtendedThinkingLevel.High);

        store.SetDefaultModelFromSettings("example-a-guided");

        Assert.Equal(ExtendedThinkingLevel.High, store.Settings.ExtendedThinkingLevel);
    }

    [Fact]
    public void HistoryRetention_KeepsExactNinetyDayCutoffAndDropsOlderRecords()
    {
        var now = new DateTimeOffset(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);
        var cutoff = now - TimeSpan.FromDays(90);
        var atCutoff = MinimalRecord("at-cutoff", cutoff);
        var older = MinimalRecord("older", cutoff.AddTicks(-1));
        var recent = MinimalRecord("recent", now.AddDays(-4));

        var retained = HistoryRetention.RetainRecent([older, atCutoff, recent], now);

        Assert.Equal(["at-cutoff", "recent"], retained.Select(record => record.Id));
    }

    [Fact]
    public void DeterministicHistoryContainsOnlyOperationalMetadataAndUtcTimestamps()
    {
        var records = MockHistory.Records;

        Assert.Equal(2, records.Count);
        foreach (var record in records)
        {
            Assert.Equal(TimeSpan.Zero, record.StartedAtUtc.Offset);
            Assert.Equal(TimeSpan.Zero, record.EndedAtUtc.Offset);
            Assert.All(record.Events, item => Assert.Equal(TimeSpan.Zero, item.OccurredAtUtc.Offset));
            Assert.False(string.IsNullOrWhiteSpace(record.TimeZoneId));
            Assert.True(record.CumulativeActiveDuration <= record.EndedAtUtc - record.StartedAtUtc);
        }
    }

    [Fact]
    public void ConfiguredCredentials_StartEmptyAndListUnconfiguredCatalogProviders()
    {
        var store = new MockUiStateStore();

        Assert.Empty(store.ConfiguredCredentials);
        Assert.False(store.HasConfiguredCredential("example-provider-a"));
        Assert.Equal(["example-provider-a", "example-provider-b"], store.GetUnconfiguredProviders().Select(p => p.Id));
    }

    [Fact]
    public void SavingMultipleProviderCredentials_KeepsEachIsolatedAndNonSecret()
    {
        var store = new MockUiStateStore();
        var notifications = 0;
        store.CredentialsChanged += () => notifications++;

        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        var savedA = Assert.Single(store.ConfiguredCredentials);
        Assert.Equal("Example Provider A", savedA.ProviderDisplayName);
        Assert.Equal(ConfiguredProviderCredential.FixedMaskPlaceholder, savedA.MaskedPlaceholder);
        Assert.Equal("Configured (preview · in-memory only)", savedA.StatusLabel);
        Assert.Equal(1, savedA.Revision);
        Assert.Equal(["example-provider-b"], store.GetUnconfiguredProviders().Select(p => p.Id));

        Assert.True(store.SaveProviderCredential("example-provider-b", "sample-key", out _));
        Assert.Equal(2, notifications);
        Assert.Empty(store.GetUnconfiguredProviders());
        Assert.Equal(["example-provider-a", "example-provider-b"], store.ConfiguredCredentials.Select(c => c.ProviderId));
        Assert.Equal(1, store.FindConfiguredCredential("example-provider-a")?.Revision);
        Assert.Equal(1, store.FindConfiguredCredential("example-provider-b")?.Revision);
    }

    [Fact]
    public void RemovingProviderCredential_ClearsOnlyTargetProviderAndAdvancesRevision()
    {
        var store = new MockUiStateStore();
        Assert.True(store.SaveProviderCredential("example-provider-a", "sample-key", out _));
        Assert.True(store.SaveProviderCredential("example-provider-b", "sample-key", out _));

        Assert.True(store.RemoveProviderCredential("example-provider-a", out _));
        Assert.False(store.HasConfiguredCredential("example-provider-a"));
        Assert.Equal(2, store.GetProviderCredentialRevision("example-provider-a"));

        Assert.True(store.HasConfiguredCredential("example-provider-b"));
        Assert.Equal(1, store.GetProviderCredentialRevision("example-provider-b"));
        Assert.Single(store.ConfiguredCredentials);

        Assert.False(store.RemoveProviderCredential("example-provider-a", out _));
        Assert.Equal(2, store.GetProviderCredentialRevision("example-provider-a"));
    }

    [Fact]
    public void SavingUnknownProviderCredential_ReturnsAnError()
    {
        var store = new MockUiStateStore();

        Assert.False(store.SaveProviderCredential("unreviewed-custom-endpoint", "sample-key", out var error));
        Assert.NotNull(error);
    }

    [Fact]
    public void SessionOverlayPosition_StartsUnsetAndDeduplicatesIdenticalUpdates()
    {
        var store = new MockUiStateStore();
        var positionNotifications = 0;
        var settingsNotifications = 0;
        store.SessionOverlayPositionChanged += _ => positionNotifications++;
        store.SettingsChanged += _ => settingsNotifications++;

        Assert.Null(store.SessionOverlayPosition);

        Assert.True(store.SetSessionOverlayPosition(312, 184));
        Assert.Equal(new OverlayPosition(312, 184), store.SessionOverlayPosition);
        Assert.Equal(1, positionNotifications);
        Assert.Equal(0, settingsNotifications);

        Assert.False(store.SetSessionOverlayPosition(312, 184));
        Assert.Equal(1, positionNotifications);

        Assert.True(store.SetSessionOverlayPosition(140, 96));
        Assert.Equal(new OverlayPosition(140, 96), store.SessionOverlayPosition);
        Assert.Equal(2, positionNotifications);
        Assert.Equal(0, settingsNotifications);
    }

    [Theory]
    [InlineData(-10, 75)]
    [InlineData(0, 75)]
    [InlineData(74, 75)]
    [InlineData(75, 75)]
    [InlineData(100, 100)]
    [InlineData(125, 125)]
    [InlineData(150, 150)]
    [InlineData(240, 150)]
    public void SessionIconSize_IsClampedToSeventyFiveThroughOneFifty(int input, int expected)
    {
        var store = new MockUiStateStore();

        store.SetSessionIconSize(input);

        Assert.Equal(expected, store.Settings.SessionIconSize.Value);
    }

    [Fact]
    public void SessionIconColor_DefaultsToWhiteSwitchesCleanlyAndDeduplicatesUpdates()
    {
        var store = new MockUiStateStore();
        var notifications = 0;
        store.SettingsChanged += _ => notifications++;

        Assert.Equal(OverlayIconColor.White, store.Settings.SessionIconColor);

        store.SetSessionIconColor(OverlayIconColor.White);
        Assert.Equal(0, notifications);

        store.SetSessionIconColor(OverlayIconColor.Black);
        Assert.Equal(OverlayIconColor.Black, store.Settings.SessionIconColor);
        Assert.Equal(1, notifications);

        store.SetSessionIconColor(OverlayIconColor.White);
        Assert.Equal(OverlayIconColor.White, store.Settings.SessionIconColor);
        Assert.Equal(2, notifications);
    }

    [Fact]
    public void HistorySelection_StartsUnselectedWithNullDetailSession()
    {
        using var store = new MockUiStateStore();

        Assert.Empty(store.HistoryRecords);
        Assert.Null(store.SelectedHistorySessionId);
        Assert.Null(store.SelectedHistorySession);
    }

    [Fact]
    public void HistorySelection_SelectToggleClearAndUnknownIdsBehavePredictably()
    {
        using var store = new MockUiStateStore();
        foreach (var record in MockHistory.Records)
        {
            Assert.True(store.RecordCompletedSession(record, MockHistory.SnapshotUtc));
        }
        var notifications = new List<string?>();
        store.SelectedHistorySessionChanged += notifications.Add;

        // Selecting a valid session opens that session cleanly
        Assert.True(store.SelectHistorySession("mock-session-2026-11-28-a"));
        Assert.Equal("mock-session-2026-11-28-a", store.SelectedHistorySessionId);
        Assert.Equal("mock-session-2026-11-28-a", store.SelectedHistorySession?.Id);

        // Selecting the already-selected session deduplicates notifications
        Assert.False(store.SelectHistorySession("mock-session-2026-11-28-a"));

        // Clicking/selecting a different session switches cleanly
        Assert.True(store.ToggleHistorySession("mock-session-2026-11-21-b"));
        Assert.Equal("mock-session-2026-11-21-b", store.SelectedHistorySessionId);
        Assert.Equal("mock-session-2026-11-21-b", store.SelectedHistorySession?.Id);

        // Clicking the already-selected row again closes the detail panel back to full width
        Assert.True(store.ToggleHistorySession("mock-session-2026-11-21-b"));
        Assert.Null(store.SelectedHistorySessionId);
        Assert.Null(store.SelectedHistorySession);

        // Clear and unknown/blank inputs remain null without spurious notifications
        Assert.False(store.ClearHistorySelection());
        Assert.False(store.SelectHistorySession("non-existent-session"));
        Assert.False(store.SelectHistorySession("   "));

        Assert.Equal(["mock-session-2026-11-28-a", "mock-session-2026-11-21-b", null], notifications);
    }

    [Fact]
    public async Task InstalledModels_TracksCatalogChangesAndClearsSelectionOnlyWhenEmpty()
    {
        var emptyCatalog = new DeskMate.Application.Catalog.MockModelCatalogService(
            TimeSpan.Zero,
            builtInProviders: Array.Empty<ProviderCatalogEntry>(),
            registryProviders: MockModelCatalog.RegistryProviders);
        using var emptyStore = new MockUiStateStore(emptyCatalog);

        Assert.Empty(emptyStore.InstalledModels);
        Assert.Null(emptyStore.Settings.SelectedModelId);

        var installed = await emptyCatalog.InstallProviderAsync("example-provider-c", TestContext.Current.CancellationToken);
        Assert.True(installed.Succeeded);
        Assert.Equal(["example-provider-c/example-c-vision"], emptyStore.InstalledModels.Select(m => m.Id));
        Assert.Equal("example-provider-c/example-c-vision", emptyStore.Settings.SelectedModelId);
    }

    private static HistoryRecord MinimalRecord(string id, DateTimeOffset endedAtUtc) =>
        new(
            id,
            endedAtUtc.AddMinutes(-1),
            endedAtUtc,
            "UTC",
            TimeSpan.FromMinutes(1),
            "example-a-guided",
            HistoryCaptureKind.Window,
            Array.Empty<HistoryLifecycleEvent>());
}
