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

        ArgumentOutOfRangeException.ThrowIfNegative(processId);

        using (_gate.EnterScope())
        {
            _currentLock = new CaptureScopeLock(windowHandle, processId, nowUtc);
        }
    }

    /// <inheritdoc />
    public void ReleaseLock()
    {
        using (_gate.EnterScope())
        {
            _currentLock = null;
        }
    }

    /// <inheritdoc />
    public bool IsAccessPermitted(nint windowHandle)
    {
        using (_gate.EnterScope())
        {
            if (_currentLock is null)
            {
                return true;
            }

            return windowHandle != nint.Zero && windowHandle == _currentLock.LockedWindowHandle;
        }
    }

    /// <inheritdoc />
    public void EnsureWindowAccessPermitted(nint windowHandle, string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);

        using (_gate.EnterScope())
        {
            if (_currentLock is not null && windowHandle != _currentLock.LockedWindowHandle)
            {
                throw new CaptureScopeViolationException(
                    $"Operation '{operationName}' on window 0x{windowHandle:X} is blocked while capture scope is locked to 0x{_currentLock.LockedWindowHandle:X} (PID {_currentLock.LockedProcessId}).");
            }
        }
    }

    /// <inheritdoc />
    public void EnsureEnumerationPermitted(string operationName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(operationName);

        using (_gate.EnterScope())
        {
            if (_currentLock is not null)
            {
                throw new CaptureScopeViolationException(
                    $"Operation '{operationName}' is blocked while capture scope is locked to window 0x{_currentLock.LockedWindowHandle:X} (PID {_currentLock.LockedProcessId}).");
            }
        }
    }
}
