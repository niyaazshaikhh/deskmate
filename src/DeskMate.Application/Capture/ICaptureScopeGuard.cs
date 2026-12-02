using DeskMate.Domain.Session;

namespace DeskMate.Application.Capture;

/// <summary>
/// Authoritative runtime guard enforcing single-window capture isolation for window-sharing sessions.
/// </summary>
public interface ICaptureScopeGuard
{
    /// <summary>
    /// Gets the active capture scope lock, or <see langword="null"/> when no single-window lock is engaged.
    /// </summary>
    CaptureScopeLock? CurrentLock { get; }

    /// <summary>
    /// Gets whether capture scope is currently locked to a single window handle.
    /// </summary>
    bool IsWindowLocked { get; }

    /// <summary>
    /// Engages a single-window lock for <paramref name="windowHandle"/> and <paramref name="processId"/>.
    /// </summary>
    void LockToWindow(nint windowHandle, int processId, DateTimeOffset nowUtc);

    /// <summary>
    /// Releases any active capture scope lock.
    /// </summary>
    void ReleaseLock();

    /// <summary>
    /// Returns whether operations targeting <paramref name="windowHandle"/> are permitted under the current lock state.
    /// </summary>
    bool IsAccessPermitted(nint windowHandle);

    /// <summary>
    /// Throws <see cref="CaptureScopeViolationException"/> if <paramref name="windowHandle"/> falls outside the active lock.
    /// </summary>
    void EnsureWindowAccessPermitted(nint windowHandle, string operationName);

    /// <summary>
    /// Throws <see cref="CaptureScopeViolationException"/> when enumerating other open windows while locked.
    /// </summary>
    void EnsureEnumerationPermitted(string operationName);
}
