namespace DeskMate.Domain;

/// <summary>Fixed UTC anchor makes all sample history deterministic and reproducible.</summary>
public static class MockHistory
{
    public static readonly DateTimeOffset SnapshotUtc =
        new(2026, 11, 30, 12, 0, 0, TimeSpan.Zero);

    public static IReadOnlyList<HistoryRecord> Records { get; } = Array.AsReadOnly(
    [
        new HistoryRecord(
            "mock-session-2026-11-28-a",
            new DateTimeOffset(2026, 11, 28, 9, 15, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 28, 9, 42, 0, TimeSpan.Zero),
            "Asia/Kolkata",
            TimeSpan.FromMinutes(24),
            "example-a-guided",
            HistoryCaptureKind.Window,
            Array.AsReadOnly(
            [
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 15, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionActivated),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 15, 2, TimeSpan.Zero), HistoryLifecycleKind.ConnectionSucceeded),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 15, 4, TimeSpan.Zero), HistoryLifecycleKind.CaptureStarted),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 31, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionInterrupted),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 34, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionResumed),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 28, 9, 42, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionEnded)
            ])),
        new HistoryRecord(
            "mock-session-2026-11-21-b",
            new DateTimeOffset(2026, 11, 21, 16, 5, 0, TimeSpan.Zero),
            new DateTimeOffset(2026, 11, 21, 16, 18, 0, TimeSpan.Zero),
            "America/Los_Angeles",
            TimeSpan.FromMinutes(13),
            "example-b-guided",
            HistoryCaptureKind.FullScreen,
            Array.AsReadOnly(
            [
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 21, 16, 5, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionActivated),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 21, 16, 5, 1, TimeSpan.Zero), HistoryLifecycleKind.ConnectionSucceeded),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 21, 16, 5, 3, TimeSpan.Zero), HistoryLifecycleKind.CaptureStarted),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 21, 16, 18, 0, TimeSpan.Zero), HistoryLifecycleKind.CaptureStopped),
                new HistoryLifecycleEvent(new DateTimeOffset(2026, 11, 21, 16, 18, 0, TimeSpan.Zero), HistoryLifecycleKind.SessionEnded)
            ]))
    ]);
}
