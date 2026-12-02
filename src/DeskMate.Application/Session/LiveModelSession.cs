using System.Text;
using System.Threading.Channels;
using DeskMate.Application.Audio;
using DeskMate.Application.Capture;
using DeskMate.Application.Providers;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Session;

public sealed record LiveReplySnapshot(ModelInteractionStatus Status, string Text);

/// <summary>Owns one provider connection and the bounded, in-memory content for its active session.</summary>
public sealed partial class LiveModelSession(IModelSessionClient client, string providerName,
    IAudioPlaybackService? audioPlayback = null, IAudioCaptureService? audioCapture = null)
{
    public static LiveModelSession Create(IModelProtocolAdapter adapter, string providerName,
        IAudioPlaybackService? audioPlayback = null, IAudioCaptureService? audioCapture = null) =>
        new(adapter.CreateSessionClient(), providerName, adapter.SupportsLiveAudio ? audioPlayback : null,
            adapter.SupportsLiveAudio ? audioCapture : null);

    private const int MaxReplyLength = 16 * 1024;
    public const int MaxPromptLength = 4096;
    private readonly IModelSessionClient _client = client;
    private readonly IAudioPlaybackService? _audioPlayback = audioPlayback;
    private readonly IAudioCaptureService? _audioCapture = audioCapture;
    private readonly object _gate = new();
    private readonly CancellationTokenSource _lifetime = new();
    private readonly StringBuilder _reply = new();
    private readonly Channel<CapturedFrame> _frames = Channel.CreateBounded<CapturedFrame>(
        new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
    private IScreenCaptureService? _capture;
    private Task _connect = Task.CompletedTask;
    private Task _receive = Task.CompletedTask;
    private Task _forward = Task.CompletedTask;
    private Task _prompt = Task.CompletedTask;
    private Task? _stop;
    private ModelInteractionStatus _status;
    private bool _isStreaming;
    private bool _faulted;

    public event EventHandler? StreamingStarted;
    public event EventHandler<string>? Disconnected;

    public string? StreamingProviderName
    {
        get
        {
            lock (_gate)
            {
                return _isStreaming && _stop is null && !_faulted ? providerName : null;
            }
        }
    }

    public LiveReplySnapshot GetReplySnapshot()
    {
        lock (_gate)
        {
            return new(_status, _reply.ToString());
        }
    }

    public Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stop is not null, this);
            return _connect = ConnectCoreAsync(request, cancellationToken);
        }
    }

    private async Task ConnectCoreAsync(ModelSessionStartRequest request, CancellationToken cancellationToken)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token, cancellationToken);
        await _client.ConnectAsync(request, linked.Token).ConfigureAwait(false);
    }

    public void StartForwarding(IScreenCaptureService capture)
    {
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_stop is not null, this);
            _capture = capture;
            capture.FrameCaptured += OnFrameCaptured;
            capture.TargetClosed += OnCaptureSourceClosed;
            StartAudio();
            _receive = Task.Run(ReceiveAsync);
            _forward = Task.Run(ForwardAsync);
        }
    }

    public bool TrySendPrompt(string text)
    {
        lock (_gate)
        {
            if (_stop is not null || _faulted || _capture is null || !_prompt.IsCompleted ||
                string.IsNullOrWhiteSpace(text) || text.Length > MaxPromptLength)
            {
                return false;
            }

            _reply.Clear();
            _status = ModelInteractionStatus.Listening;
            ClearPlayback();
            _echoGate.Reset();
            _prompt = Task.Run(() => SendPromptAsync(text));
            return true;
        }
    }

    private void OnFrameCaptured(object? sender, CapturedFrame frame)
    {
        if (frame.MimeType == "image/jpeg" && !frame.EncodedBytes.IsEmpty && frame.Width > 0 && frame.Height > 0)
        {
            _frames.Writer.TryWrite(frame);
        }
    }

    private async Task ForwardAsync()
    {
        try
        {
            await foreach (var frame in _frames.Reader.ReadAllAsync(_lifetime.Token).ConfigureAwait(false))
            {
                lock (_gate)
                {
                    if (_faulted || _stop is not null)
                    {
                        return;
                    }
                }

                await _client.SendScreenFrameAsync(frame.EncodedBytes, frame.MimeType, _lifetime.Token).ConfigureAwait(false);
                lock (_gate)
                {
                    if (_isStreaming || _stop is not null || _faulted)
                    {
                        continue;
                    }

                    _isStreaming = true;
                }

                StreamingStarted?.Invoke(this, EventArgs.Empty);
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ReportDisconnect("DeskMate couldn’t send a screen frame to the provider.");
        }
    }

    private async Task SendPromptAsync(string text)
    {
        try
        {
            await _client.SendTextAsync(text, cancellationToken: _lifetime.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ReportDisconnect("DeskMate couldn’t send the prompt to the provider.");
        }
    }

    private async Task ReceiveAsync()
    {
        try
        {
            await foreach (var item in _client.ReceiveEventsAsync(_lifetime.Token).ConfigureAwait(false))
            {
                if (item is ModelSessionFaultEvent failure)
                {
                    ReportDisconnect(failure.Message);
                    return;
                }

                lock (_gate)
                {
                    if (_faulted || _stop is not null)
                    {
                        return;
                    }

                    switch (item)
                    {
                        case ModelInteractionStatusEvent status:
                            _status = status.Status;
                            break;
                        case ModelTextDeltaEvent { IsThoughtSummary: false } text:
                            var count = Math.Min(MaxReplyLength - _reply.Length, text.Text.Length);
                            _reply.Append(text.Text.AsSpan(0, count));
                            break;
                        case ModelAudioChunkEvent { Channels: 1 } audio:
                            PlayAudio(audio);
                            break;
                        case ModelTurnInterruptedEvent:
                            ClearPlayback();
                            break;
                    }
                }
            }

            ReportDisconnect("The provider closed the live connection.");
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            ReportDisconnect("The live provider connection was interrupted.");
        }
    }

    private void ReportDisconnect(string message)
    {
        lock (_gate)
        {
            if (_faulted || _stop is not null)
            {
                return;
            }

            _faulted = true;
            _frames.Writer.TryComplete();
            StopAudio();
        }

        Disconnected?.Invoke(this, message);
    }

    public Task StopAsync()
    {
        lock (_gate)
        {
            if (_stop is not null)
            {
                return _stop;
            }

            _reply.Clear();
            _status = ModelInteractionStatus.Idle;
            _frames.Writer.TryComplete();
            StopAudio();
            if (_capture is { } capture)
            {
                capture.FrameCaptured -= OnFrameCaptured;
                capture.TargetClosed -= OnCaptureSourceClosed;
                _capture = null;
            }

            return _stop = Task.Run(CloseAsync);
        }
    }

    private async Task CloseAsync()
    {
        if (!_connect.IsCompleted)
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
        }

        await IgnoreCleanupFaultAsync(_connect).ConfigureAwait(false);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(1));
            await _client.DisconnectAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // A broken connection may already be closed.
        }
        finally
        {
            await _lifetime.CancelAsync().ConfigureAwait(false);
            await Task.WhenAll(_receive, _forward, _prompt, _sendMicrophone).ConfigureAwait(false);
            while (_frames.Reader.TryRead(out _)) { }

            try
            {
                await _client.DisposeAsync().ConfigureAwait(false);
            }
            finally
            {
                _lifetime.Dispose();
            }
        }
    }

    private static async Task IgnoreCleanupFaultAsync(Task operation)
    {
        try
        {
            await operation.ConfigureAwait(false);
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // Startup errors are handled by the coordinator.
        }
    }
}
