using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Domain;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class HistoryViewTests
{
    [Fact]
    public void SessionStatus_DistinguishesInterruptedResumedAndCompletedRecords()
    {
        var records = new MockUiStateStore().History;
        var interrupted = Assert.Single(records, r => r.Id == "mock-session-2026-11-28-a");
        var completed = Assert.Single(records, r => r.Id == "mock-session-2026-11-21-b");

        var interruptedStatus = HistoryViewLogic.ResolveSessionStatus(interrupted);
        Assert.Equal("Interrupted & resumed", interruptedStatus.Label);
        Assert.True(interruptedStatus.IsInterrupted);
        Assert.False(interruptedStatus.HasFailure);

        var completedStatus = HistoryViewLogic.ResolveSessionStatus(completed);
        Assert.Equal("Completed", completedStatus.Label);
        Assert.False(completedStatus.IsInterrupted);
        Assert.False(completedStatus.HasFailure);
    }

    [Fact]
    public void TimelineEntries_ClassifyVisualKindsAndFormatElapsedOffsets()
    {
        var interrupted = Assert.Single(MockHistory.Records, r => r.Id == "mock-session-2026-11-28-a");

        Assert.Equal(
            [
                HistoryTimelineVisualKind.Endpoint,
                HistoryTimelineVisualKind.Operational,
                HistoryTimelineVisualKind.Operational,
                HistoryTimelineVisualKind.Warning,
                HistoryTimelineVisualKind.Success,
                HistoryTimelineVisualKind.Endpoint
            ],
            interrupted.Events.Select(e => HistoryViewLogic.ResolveTimelineVisualKind(e.Kind)));

        Assert.Equal(
            [
                "+00:00 · Activation confirmed",
                "+00:02 · Transport ready",
                "+00:04 · Capture feed active",
                "+16:00 · Active timer paused",
                "+19:00 · Connection & timer restored",
                "+27:00 · Session closed"
            ],
            interrupted.Events.Select(e =>
                HistoryViewLogic.ResolveEventDetail(e.Kind, interrupted.StartedAtUtc, e.OccurredAtUtc)));

        Assert.Equal(
            [
                "Session started",
                "Connected to provider",
                "Capture started",
                "Session interrupted",
                "Session resumed",
                "Session ended"
            ],
            interrupted.Events.Select(e => HistoryViewLogic.ResolveEventTitle(e.Kind)));
    }

    [Fact]
    public void Formatting_UsesOriginalTimeZonesAndOperationalMetadataOnly()
    {
        var interrupted = Assert.Single(MockHistory.Records, r => r.Id == "mock-session-2026-11-28-a");
        var completed = Assert.Single(MockHistory.Records, r => r.Id == "mock-session-2026-11-21-b");

        Assert.Equal("Session #0142", HistoryViewLogic.FormatSessionBadge(interrupted.Id));
        Assert.Equal("Session #0139", HistoryViewLogic.FormatSessionBadge(completed.Id));

        Assert.Equal("Aster Guided", HistoryViewLogic.ResolveModelShortLabel(interrupted.ModelId));
        Assert.Equal("Birch Guided", HistoryViewLogic.ResolveModelShortLabel(completed.ModelId));

        Assert.Equal("Window", HistoryViewLogic.ResolveCaptureLabel(interrupted.CaptureKind));
        Assert.Equal("Main display", HistoryViewLogic.ResolveCaptureLabel(completed.CaptureKind));

        Assert.Equal("24 min", HistoryViewLogic.FormatActiveDuration(interrupted.CumulativeActiveDuration, includeActiveSuffix: false));
        Assert.Equal("24 min active", HistoryViewLogic.FormatActiveDuration(interrupted.CumulativeActiveDuration));

        Assert.Equal("Nov 28, 2026 · 14:45 IST", HistoryViewLogic.FormatStartTimestampWithZone(interrupted));
        Assert.Equal("Nov 28, 2026 · 14:45 – 15:12 IST", HistoryViewLogic.FormatDateRangeWithZone(interrupted));
        Assert.Equal("14:45:00 IST", HistoryViewLogic.FormatEventTimeWithZone(interrupted.StartedAtUtc, interrupted.TimeZoneId));

        Assert.Equal("Nov 21, 2026 · 08:05 PST", HistoryViewLogic.FormatStartTimestampWithZone(completed));
        Assert.Equal("Nov 21, 2026 · 08:05 – 08:18 PST", HistoryViewLogic.FormatDateRangeWithZone(completed));
    }

    [Fact]
    public void ElapsedOffset_FormatsMultiHourSpansAndClampsNegativeDeltas()
    {
        var start = new DateTimeOffset(2026, 11, 28, 9, 0, 0, TimeSpan.Zero);

        Assert.Equal("+00:00", HistoryViewLogic.FormatElapsedOffset(start, start.AddSeconds(-5)));
        Assert.Equal("+1:05:09", HistoryViewLogic.FormatElapsedOffset(start, start.AddHours(1).AddMinutes(5).AddSeconds(9)));
    }
}
