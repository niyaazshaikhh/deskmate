namespace DeskMate.Application.Audio;

/// <summary>Suppresses microphone forwarding during playback and for its acoustic tail.</summary>
public sealed class EchoSuppressionGate(TimeProvider? timeProvider = null, TimeSpan? tailHoldoff = null)
{
    private readonly TimeProvider _clock = timeProvider ?? TimeProvider.System;
    private readonly TimeSpan _tail = tailHoldoff ?? TimeSpan.FromMilliseconds(400);
    private readonly object _gate = new();
    private bool _wasPlaying;
    private long? _drainedAt;

    public bool ShouldSuppress(bool isActivelyPlaying)
    {
        lock (_gate)
        {
            if (isActivelyPlaying)
            {
                _wasPlaying = true;
                _drainedAt = null;
                return true;
            }

            if (_wasPlaying)
            {
                _wasPlaying = false;
                _drainedAt = _clock.GetTimestamp();
            }

            return _drainedAt is { } drainedAt && _clock.GetElapsedTime(drainedAt) < _tail;
        }
    }

    public void Reset()
    {
        lock (_gate)
        {
            _wasPlaying = false;
            _drainedAt = null;
        }
    }
}
