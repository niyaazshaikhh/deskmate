using DeskMate.Application;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class MockUiStateStoreTests
{
    [Fact]
    public void Defaults_AreSharedAndDoNotPreselectAModel()
    {
        var store = new MockUiStateStore();

        Assert.Null(store.Settings.SelectedModelId);
        Assert.Null(store.Settings.ExtendedThinkingLevel);
        Assert.Equal(CaptureSource.Window, store.Settings.CaptureSource);
        Assert.Equal(AppearanceTheme.System, store.Settings.Theme);
        Assert.Equal(CloseBehavior.HideToTray, store.Settings.CloseBehavior);
        Assert.Equal(new SessionShortcut('G'), store.Settings.Shortcut);
        Assert.Equal(100, store.Settings.SessionIconOpacity.Value);
    }

    [Fact]
    public void ModelAndSettingsEntryPointsShareTheSameSelection()
    {
        var store = new MockUiStateStore();

        store.SelectModelFromModelPage("example-a-guided");
        Assert.Equal("example-a-guided", store.Settings.SelectedModelId);
        Assert.Equal(ExtendedThinkingLevel.Low, store.Settings.ExtendedThinkingLevel);

        store.SetDefaultModelFromSettings("example-b-guided");
        Assert.Equal("example-b-guided", store.Settings.SelectedModelId);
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
        var records = new MockUiStateStore().History;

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
