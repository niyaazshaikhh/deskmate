namespace DeskMate.Domain.Session;

/// <summary>Tracks cumulative Active time and pauses cleanly during interruption or reconnect.</summary>
public sealed class ActiveTimeTracker
{
    private TimeSpan _accumulated;
    private TimeSpan _segmentElapsed;
    private DateTimeOffset? _segmentStartedAtUtc;

    public bool IsRunning => _segmentStartedAtUtc is not null;

    public void Start(DateTimeOffset nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        Reset();
        _segmentStartedAtUtc = nowUtc;
    }

    public void Resume(DateTimeOffset nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (IsRunning)
        {
            throw new InvalidOperationException("Active time is already running.");
        }

        _segmentStartedAtUtc = nowUtc;
    }

    public TimeSpan Pause(DateTimeOffset nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (_segmentStartedAtUtc is { } startedAt)
        {
            _accumulated += ObserveSegmentElapsed(nowUtc - startedAt);
            _segmentElapsed = TimeSpan.Zero;
            _segmentStartedAtUtc = null;
        }

        return _accumulated;
    }

    public TimeSpan ElapsedAt(DateTimeOffset nowUtc)
    {
        EnsureUtc(nowUtc, nameof(nowUtc));
        if (_segmentStartedAtUtc is not { } startedAt)
        {
            return _accumulated;
        }

        return _accumulated + ObserveSegmentElapsed(nowUtc - startedAt);
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        _segmentElapsed = TimeSpan.Zero;
        _segmentStartedAtUtc = null;
    }

    private TimeSpan ObserveSegmentElapsed(TimeSpan elapsed)
    {
        // Keep the previous reading when the wall clock steps backwards.
        if (elapsed > _segmentElapsed)
        {
            _segmentElapsed = elapsed;
        }

        return _segmentElapsed;
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Active-time timestamps must use UTC offset zero.", parameterName);
        }
    }
}
