namespace DeskMate.Domain.Session;

/// <summary>
/// Immutable single-window capture boundary binding an active sharing session to one window handle and owning process.
/// </summary>
public sealed record CaptureScopeLock(
    nint LockedWindowHandle,
    int LockedProcessId,
    DateTimeOffset LockedAtUtc);

/// <summary>
/// Exception thrown when an operation attempts to enumerate, inspect, focus, or capture outside an active <see cref="CaptureScopeLock"/>.
/// </summary>
public sealed class CaptureScopeViolationException : InvalidOperationException
{
    public CaptureScopeViolationException(string message)
        : base(message)
    {
    }
}
