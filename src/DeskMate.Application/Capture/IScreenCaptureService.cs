using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Capture;

public sealed record CapturedFrame(ReadOnlyMemory<byte> EncodedBytes, string MimeType, int Width, int Height, DateTimeOffset CapturedAtUtc);

public sealed record CapturedFrameMetadata(int Width, int Height, int ByteCount, DateTimeOffset CapturedAtUtc)
{
    public static CapturedFrameMetadata FromFrame(CapturedFrame frame) =>
        new(frame.Width, frame.Height, frame.EncodedBytes.Length, frame.CapturedAtUtc);
}

public sealed record CaptureStartOptions(
    CaptureSource Source, nint WindowHandle, int WindowProcessId, TimeSpan FrameInterval,
    int MaxFrameWidth = 1280, double JpegQuality = 0.75)
{
    public CaptureScopeLock? ValidateScope(ICaptureScopeGuard scopeGuard)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(FrameInterval, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxFrameWidth);
        if (!double.IsFinite(JpegQuality) || JpegQuality is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(JpegQuality));
        }

        var scope = scopeGuard.CurrentLock;
        if (Source == CaptureSource.Window)
        {
            if (scope is null || scope.LockedWindowHandle != WindowHandle || scope.LockedProcessId != WindowProcessId)
            {
                throw new CaptureScopeViolationException("Window capture requires an exact active capture scope.");
            }

            scopeGuard.EnsureWindowAccessPermitted(WindowHandle, WindowProcessId, "Start window capture");
        }
        else if (Source != CaptureSource.FullScreen)
        {
            throw new ArgumentOutOfRangeException(nameof(Source));
        }
        else if (scope is not null || WindowHandle != 0 || WindowProcessId != 0)
        {
            throw new CaptureScopeViolationException("Main-display capture requires an unlocked capture scope and no window target.");
        }

        return scope;
    }

    public (int Width, int Height) ScaleFrame(int width, int height)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxFrameWidth);
        return width <= MaxFrameWidth
            ? (width, height)
            : (MaxFrameWidth, Math.Max(1, (int)Math.Round(height * ((double)MaxFrameWidth / width))));
    }
}

public sealed class ScreenCaptureException(SessionFailureCode failure, string message, int nativeError = 0) : Exception(message)
{
    public SessionFailureCode Failure { get; } = failure;
    public int NativeError { get; } = nativeError;
}

public interface IScreenCaptureService : IAsyncDisposable
{
    bool IsSupported { get; }
    bool IsCapturing { get; }
    long CapturedFrameCount { get; }
    CapturedFrameMetadata? LastFrameMetadata { get; }
    event EventHandler<CapturedFrame>? FrameCaptured;
    event EventHandler? TargetClosed;
    Task StartAsync(CaptureStartOptions options, CancellationToken cancellationToken = default);
    Task StopAsync(CancellationToken cancellationToken = default);
}
