using DeskMate.Domain.Session;

namespace DeskMate.Application.Capture;

/// <summary>Checks the current window lock independently of presentation timers.</summary>
public sealed class SessionWindowWatchdog : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(1);
    private readonly Lock _sync = new();
    private readonly ICaptureScopeGuard _guard;
    private readonly Func<nint, int, bool> _validate;
    private readonly Action<CaptureScopeLock> _reportLoss;
    private readonly TimeProvider _timeProvider;
    private ITimer? _timer;
    private CaptureScopeLock? _reportedLock;
    private int _checking;
    private bool _disposed;

    public SessionWindowWatchdog(
        ICaptureScopeGuard guard,
        Func<nint, int, bool> validate,
        Action<CaptureScopeLock> reportLoss,
        TimeProvider? timeProvider = null)
    {
        _guard = guard;
        _validate = validate;
        _reportLoss = reportLoss;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _guard.LockChanged += OnLockChanged;
        OnLockChanged(null, EventArgs.Empty);
    }

    private void OnLockChanged(object? sender, EventArgs e)
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return;
            }

            if (_guard.CurrentLock is null)
            {
                _timer?.Dispose();
                _timer = null;
                _reportedLock = null;
            }
            else
            {
                _timer ??= _timeProvider.CreateTimer(CheckTarget, null, Interval, Interval);
            }
        }
    }

    private void CheckTarget(object? state)
    {
        if (Interlocked.Exchange(ref _checking, 1) != 0)
        {
            return;
        }

        try
        {
            if (_guard.CurrentLock is not { } target ||
                _validate(target.LockedWindowHandle, target.LockedProcessId))
            {
                return;
            }

            lock (_sync)
            {
                if (_disposed || ReferenceEquals(_reportedLock, target) ||
                    !ReferenceEquals(_guard.CurrentLock, target))
                {
                    return;
                }

                _reportedLock = target;
            }

            _reportLoss(target);
        }
        finally
        {
            Volatile.Write(ref _checking, 0);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _guard.LockChanged -= OnLockChanged;
            _timer?.Dispose();
            _timer = null;
            _reportedLock = null;
        }
    }
}
