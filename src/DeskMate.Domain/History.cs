namespace DeskMate.Domain;

public enum HistoryCaptureKind
{
    Window,
    FullScreen
}

public enum HistoryLifecycleKind
{
    SessionActivated,
    ConnectionSucceeded,
    CaptureStarted,
    SessionInterrupted,
    SessionResumed,
    CaptureStopped,
    SessionEnded,
    ConnectionFailed
}

/// <summary>Operational event with no user content or machine/window identifiers.</summary>
public sealed record HistoryLifecycleEvent(
    DateTimeOffset OccurredAtUtc,
    HistoryLifecycleKind Kind);

/// <summary>
/// Minimal operational session metadata. The schema intentionally has no fields for transcripts,
/// screenshots, audio, keys, prompts, responses, or window titles.
/// </summary>
public sealed record HistoryRecord(
    string Id,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset EndedAtUtc,
    string TimeZoneId,
    TimeSpan CumulativeActiveDuration,
    string ModelId,
    HistoryCaptureKind CaptureKind,
    IReadOnlyList<HistoryLifecycleEvent> Events);

public static class HistoryRetention
{
    public static readonly TimeSpan RetentionPeriod = TimeSpan.FromDays(90);

    /// <summary>Retains records whose end time is on or after the exact 90-day cutoff.</summary>
    public static IReadOnlyList<HistoryRecord> RetainRecent(
        IEnumerable<HistoryRecord> records,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(records);
        EnsureUtc(nowUtc, nameof(nowUtc));

        var cutoff = nowUtc - RetentionPeriod;
        return records
            .Where(record =>
            {
                EnsureUtc(record.StartedAtUtc, nameof(record.StartedAtUtc));
                EnsureUtc(record.EndedAtUtc, nameof(record.EndedAtUtc));
                ArgumentNullException.ThrowIfNull(record.Events);
                foreach (var item in record.Events)
                {
                    EnsureUtc(item.OccurredAtUtc, nameof(item.OccurredAtUtc));
                }

                return record.EndedAtUtc >= cutoff;
            })
            .ToArray();
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("History timestamps must use UTC offset zero.", parameterName);
        }
    }
}
