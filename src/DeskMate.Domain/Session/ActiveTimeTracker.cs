namespace DeskMate.Domain.Session;

/// <summary>Tracks cumulative Active time and pauses cleanly during interruption or reconnect.</summary>
public sealed class ActiveTimeTracker
{
    private TimeSpan _accumulated;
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
            if (nowUtc < startedAt)
            {
                throw new ArgumentOutOfRangeException(nameof(nowUtc), "Pause time cannot precede the active segment.");
            }

            _accumulated += nowUtc - startedAt;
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

        if (nowUtc < startedAt)
        {
            throw new ArgumentOutOfRangeException(nameof(nowUtc), "Current time cannot precede the active segment.");
        }

        return _accumulated + (nowUtc - startedAt);
    }

    public void Reset()
    {
        _accumulated = TimeSpan.Zero;
        _segmentStartedAtUtc = null;
    }

    private static void EnsureUtc(DateTimeOffset value, string parameterName)
    {
        if (value.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Active-time timestamps must use UTC offset zero.", parameterName);
        }
    }
}
