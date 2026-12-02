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

    /// <summary>Raised when a window lock is engaged or released.</summary>
    event EventHandler? LockChanged;

    /// <summary>
    /// Gets whether capture scope is currently locked to a window and its owning process.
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
    /// Checks the window handle and its current owning process against the same lock snapshot.
    /// </summary>
    bool IsAccessPermitted(nint windowHandle, int processId);

    /// <summary>
    /// Throws <see cref="CaptureScopeViolationException"/> when the handle and process do not match the active lock.
    /// </summary>
    void EnsureWindowAccessPermitted(nint windowHandle, int processId, string operationName);

    /// <summary>
    /// Throws <see cref="CaptureScopeViolationException"/> when enumerating other open windows while locked.
    /// </summary>
    void EnsureEnumerationPermitted(string operationName);
}
