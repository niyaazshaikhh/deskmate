namespace DeskMate.Application.Capture;

/// <summary>Raw 32-bit BGRA pixel buffer returned by OS window/icon capture without UI toolkit dependencies.</summary>
public sealed record WindowThumbnailBytes(
    int Width,
    int Height,
    int Stride,
    byte[] BgraPixels);

/// <summary>Discovery metadata for an interactive top-level application window candidate.</summary>
public sealed record OpenWindowCandidate(
    nint Handle,
    string Title,
    string ProcessName,
    bool IsMinimized,
    int ProcessId = 0);

/// <summary>OS-agnostic boundary for discovering open application windows and capturing live preview thumbnails.</summary>
public interface IWindowPickerService
{
    Task<IReadOnlyList<OpenWindowCandidate>> GetOpenWindowsAsync(CancellationToken ct = default);

    Task<WindowThumbnailBytes?> CaptureThumbnailAsync(
        nint windowHandle,
        int maxWidth = 320,
        int maxHeight = 180,
        CancellationToken ct = default,
        int expectedProcessId = 0);

    Task<WindowThumbnailBytes?> GetAppIconAsync(
        nint windowHandle,
        int size = 32,
        CancellationToken ct = default,
        int expectedProcessId = 0);

    /// <summary>
    /// Cancels and drains picker work. The returned lease keeps admission closed until disposed.
    /// A null result means the caller must abandon the capture lock attempt.
    /// </summary>
    Task<IDisposable?> DrainPendingWorkAsync(TimeSpan timeout);

    OpenWindowCandidate? GetCurrentForegroundWindow();

    bool TryFocusWindow(nint windowHandle, int expectedProcessId = 0);

    /// <summary>
    /// Verifies that <paramref name="windowHandle"/> still exists and matches <paramref name="expectedProcessId"/> when specified.
    /// </summary>
    bool ValidateWindowIntegrity(nint windowHandle, int expectedProcessId);
}
