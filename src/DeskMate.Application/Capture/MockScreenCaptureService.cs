namespace DeskMate.Application.Capture;

public sealed class MockScreenCaptureService(ICaptureScopeGuard scopeGuard) : IScreenCaptureService
{
    private bool _disposed;

    public bool IsSupported => !_disposed;
    public bool IsCapturing { get; private set; }
    public long CapturedFrameCount { get; private set; }
    public CapturedFrameMetadata? LastFrameMetadata { get; private set; }
    public event EventHandler<CapturedFrame>? FrameCaptured;
    public event EventHandler? TargetClosed;

    public Task StartAsync(CaptureStartOptions options, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        cancellationToken.ThrowIfCancellationRequested();
        options.ValidateScope(scopeGuard);
        IsCapturing = true;
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IsCapturing = false;
        CapturedFrameCount = 0;
        LastFrameMetadata = null;
        return Task.CompletedTask;
    }

    public void PublishFrame(CapturedFrame frame)
    {
        if (!IsCapturing || frame.EncodedBytes.IsEmpty || frame.Width <= 0 || frame.Height <= 0)
        {
            return;
        }

        LastFrameMetadata = CapturedFrameMetadata.FromFrame(frame);
        CapturedFrameCount++;
        FrameCaptured?.Invoke(this, frame);
    }

    public void CloseTarget()
    {
        if (!IsCapturing)
        {
            return;
        }

        _ = StopAsync();
        TargetClosed?.Invoke(this, EventArgs.Empty);
    }

    public async ValueTask DisposeAsync()
    {
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
    }
}
