using System.Threading.Channels;
using DeskMate.Application.Audio;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Session;

public readonly record struct LiveAudioSnapshot(bool CanEnableMicrophone, bool MicrophoneEnabled,
    string? MicrophoneNotice, bool PlaybackUnavailable);

public sealed partial class LiveModelSession
{
    private const string MicrophoneMime = "audio/pcm;rate=16000";
    private const int MaxMicrophoneChunkBytes = IAudioCaptureService.DefaultSampleRate * sizeof(short) / 10;
    private const string DefaultMicrophoneFailure = "Microphone unavailable. Check your device and Windows microphone privacy settings.";
    private readonly EchoSuppressionGate _echoGate = new();
    private Channel<MicrophoneChunk>? _microphoneChunks;
    private MicrophoneRun? _microphone;
    private Task _sendMicrophone = Task.CompletedTask;
    private bool _audioStarted;
    private bool _playbackFailed;
    private string? _microphoneNotice;

    public event EventHandler? AudioStateChanged;

    public LiveAudioSnapshot GetAudioSnapshot()
    {
        lock (_gate)
        {
            return new(_audioStarted && _audioCapture?.IsSupported == true, _microphone is not null,
                _microphoneNotice, _audioStarted && _audioPlayback is not null && (_playbackFailed || !_audioPlayback.IsPlaying));
        }
    }

    public void SetMicrophoneEnabled(bool enabled)
    {
        lock (_gate)
        {
            if (!_audioStarted || _faulted || enabled == (_microphone is not null) ||
                (enabled && _capture?.IsCapturing != true))
            {
                return;
            }

            _microphoneNotice = null;
            if (!enabled)
            {
                StopMicrophone();
            }
            else if (_audioCapture?.IsSupported != true)
            {
                _microphoneNotice = DefaultMicrophoneFailure;
            }
            else
            {
                Volatile.Write(ref _microphone, new MicrophoneRun());
                try
                {
                    if (!_audioCapture.TryStart(out var error))
                    {
                        StopMicrophone(error ?? DefaultMicrophoneFailure);
                    }
                    else
                    {
                        TryPlaybackOperation(static playback => playback.SetVoiceCallMode(true));
                    }
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    StopMicrophone(DefaultMicrophoneFailure);
                }
            }
        }

        AudioStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StartAudio()
    {
        _audioStarted = true;
        if (_audioCapture is { IsSupported: true })
        {
            _microphoneChunks = Channel.CreateBounded<MicrophoneChunk>(
                new BoundedChannelOptions(4) { FullMode = BoundedChannelFullMode.DropOldest });
            _audioCapture.AudioChunkCaptured += OnMicrophoneChunk;
            _audioCapture.CaptureError += OnMicrophoneError;
            _sendMicrophone = Task.Run(SendMicrophoneAsync);
        }

        if (_audioPlayback?.IsSupported == true)
        {
            TryPlaybackOperation(static playback => playback.Start());
        }
    }

    private void OnMicrophoneChunk(object? sender, ReadOnlyMemory<byte> bytes)
    {
        if (Volatile.Read(ref _microphone) is { } run && !run.Token.IsCancellationRequested && !ShouldSuppressMicrophone() &&
            bytes.Length is > 0 and <= MaxMicrophoneChunkBytes && (bytes.Length & 1) == 0)
        {
            _microphoneChunks?.Writer.TryWrite(new(run, bytes.ToArray()));
        }
    }

    private async Task SendMicrophoneAsync()
    {
        await foreach (var chunk in _microphoneChunks!.Reader.ReadAllAsync().ConfigureAwait(false))
        {
            if (!ReferenceEquals(Volatile.Read(ref _microphone), chunk.Run) || chunk.Run.Token.IsCancellationRequested ||
                ShouldSuppressMicrophone())
            {
                continue;
            }

            try
            {
                await _client.SendAudioChunkAsync(chunk.Bytes, MicrophoneMime, chunk.Run.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (chunk.Run.Token.IsCancellationRequested)
            {
                // Muting cancels queued data for this activation.
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                DisableFailedMicrophone(chunk.Run, "Microphone audio could not be sent. You can turn the microphone on again.");
            }
        }
    }

    private bool ShouldSuppressMicrophone() => _echoGate.ShouldSuppress(_audioPlayback?.IsActivelyPlayingAudio == true);

    private void OnMicrophoneError(object? sender, string message)
    {
        if (Volatile.Read(ref _microphone) is { } run && _audioCapture?.IsCapturing == false)
        {
            // Some audio backends raise this event on a device thread that Stop must join.
            _ = Task.Run(() => DisableFailedMicrophone(run, message));
        }
    }

    private void DisableFailedMicrophone(MicrophoneRun run, string message)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(run, _microphone))
            {
                return;
            }

            StopMicrophone(message);
        }

        AudioStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StopMicrophone(string? message = null)
    {
        _microphoneNotice = message;
        if (Interlocked.Exchange(ref _microphone, null) is not { } run)
        {
            return;
        }

        run.Stop();
        try
        {
            _audioCapture!.Stop();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            _microphoneNotice ??= DefaultMicrophoneFailure;
        }
        finally
        {
            while (_microphoneChunks?.Reader.TryRead(out _) == true) { }
            if (_audioStarted)
            {
                TryPlaybackOperation(static playback => playback.SetVoiceCallMode(false));
            }
        }
    }

    private void OnCaptureSourceClosed(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            StopAudio();
        }

        AudioStateChanged?.Invoke(this, EventArgs.Empty);
    }

    private void StopAudio()
    {
        if (!_audioStarted)
        {
            return;
        }

        _audioStarted = false;
        if (_microphoneChunks is { } chunks)
        {
            _audioCapture!.AudioChunkCaptured -= OnMicrophoneChunk;
            _audioCapture.CaptureError -= OnMicrophoneError;
            StopMicrophone();
            chunks.Writer.TryComplete();
        }

        TryPlaybackOperation(static playback => playback.Stop());
        _echoGate.Reset();
    }

    private void PlayAudio(ModelAudioChunkEvent audio)
    {
        if (_audioStarted && !_playbackFailed && _audioPlayback is not null)
        {
            try
            {
                if (_audioPlayback.IsPlaying && audio.PcmBytes.Length >= sizeof(short))
                {
                    // WASAPI can consume a short packet before the next buffer-depth observation.
                    _echoGate.ShouldSuppress(true);
                    while (_microphoneChunks?.Reader.TryRead(out _) == true) { }
                }

                _audioPlayback.EnqueuePcm(audio.PcmBytes.Span, audio.SampleRateHz);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _playbackFailed = true;
                TryPlaybackOperation(static playback => playback.Stop());
            }
        }
    }

    private void ClearPlayback()
    {
        if (_audioStarted)
        {
            TryPlaybackOperation(static playback => playback.ClearBuffer());
        }
    }

    private void TryPlaybackOperation(Action<IAudioPlaybackService> operation)
    {
        if (_audioPlayback is not null)
        {
            try
            {
                operation(_audioPlayback);
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                _playbackFailed = true;
            }
        }
    }

    private readonly record struct MicrophoneChunk(MicrophoneRun Run, byte[] Bytes);

    private sealed class MicrophoneRun
    {
        private readonly CancellationTokenSource _stop = new();
        public MicrophoneRun() => Token = _stop.Token;
        public CancellationToken Token { get; }

        public void Stop()
        {
            _stop.Cancel();
            _stop.Dispose();
        }
    }
}
