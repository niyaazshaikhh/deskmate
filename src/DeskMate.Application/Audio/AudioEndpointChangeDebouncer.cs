namespace DeskMate.Application.Audio;

/// <summary>Coalesces endpoint notifications into one refresh after the last change.</summary>
public sealed class AudioEndpointChangeDebouncer : IDisposable
{
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(200);
    private readonly TimeProvider _clock;
    private readonly Action _refresh;
    private readonly ITimer _timer;
    private readonly object _gate = new();
    private long? _lastChange;
    private bool _disposed;

    public AudioEndpointChangeDebouncer(Action refresh, TimeProvider? timeProvider = null)
    {
        _refresh = refresh;
        _clock = timeProvider ?? TimeProvider.System;
        _timer = _clock.CreateTimer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Notify()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _lastChange = _clock.GetTimestamp();
            _timer.Change(QuietPeriod, Timeout.InfiniteTimeSpan);
        }
    }

    private void OnTimer(object? state)
    {
        lock (_gate)
        {
            if (_disposed || _lastChange is not { } lastChange)
            {
                return;
            }

            var remaining = QuietPeriod - _clock.GetElapsedTime(lastChange);
            if (remaining > TimeSpan.Zero)
            {
                _timer.Change(remaining, Timeout.InfiniteTimeSpan);
                return;
            }

            _lastChange = null;
        }

        _refresh();
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _timer.Dispose();
        }
    }
}
