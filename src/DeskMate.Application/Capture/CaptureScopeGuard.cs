using DeskMate.Domain.Session;

namespace DeskMate.Application.Capture;

/// <summary>
/// Thread-safe default implementation of <see cref="ICaptureScopeGuard"/>.
/// </summary>
public sealed class CaptureScopeGuard : ICaptureScopeGuard
{
    private readonly Lock _gate = new();
    private CaptureScopeLock? _currentLock;

    /// <inheritdoc />
    public event EventHandler? LockChanged;

    /// <inheritdoc />
    public CaptureScopeLock? CurrentLock
    {
        get
        {
            using (_gate.EnterScope())
            {
                return _currentLock;
            }
        }
    }

    /// <inheritdoc />
    public bool IsWindowLocked
    {
        get
        {
            using (_gate.EnterScope())
            {
                return _currentLock is not null;
            }
        }
    }

    /// <inheritdoc />
    public void LockToWindow(nint windowHandle, int processId, DateTimeOffset nowUtc)
    {
        if (windowHandle == nint.Zero)
        {
            throw new ArgumentException("Window handle cannot be zero.", nameof(windowHandle));
        }

        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(processId);

        using (_gate.EnterScope())
        {
            _currentLock = new CaptureScopeLock(windowHandle, processId, nowUtc);
        }

        LockChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public void ReleaseLock()
    {
        using (_gate.EnterScope())
        {
            if (_currentLock is null)
            {
                return;
            }

            _currentLock = null;
        }

        LockChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <inheritdoc />
    public bool IsAccessPermitted(nint windowHandle, int processId)
    {
        using (_gate.EnterScope())
        {
            return IsAccessPermittedLocked(windowHandle, processId);
        }
    }

    /// <inheritdoc />
    public void EnsureWindowAccessPermitted(nint windowHandle, int processId, string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);

        using (_gate.EnterScope())
        {
            if (!IsAccessPermittedLocked(windowHandle, processId))
            {
                throw new CaptureScopeViolationException(
                    $"Operation '{operationName}' is blocked for a window outside the current capture scope.");
            }
        }
    }

    private bool IsAccessPermittedLocked(nint windowHandle, int processId) =>
        _currentLock is null ||
        (windowHandle == _currentLock.LockedWindowHandle && processId == _currentLock.LockedProcessId);

    /// <inheritdoc />
    public void EnsureEnumerationPermitted(string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);

        using (_gate.EnterScope())
        {
            if (_currentLock is not null)
            {
                throw new CaptureScopeViolationException(
                    $"Operation '{operationName}' is blocked while capture scope is locked to a single window.");
            }
        }
    }
}
