using DeskMate.Application.Audio;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace DeskMate.App.Audio;

#pragma warning disable CS0618 // Milestone 5 uses the WasapiCapture API from the pinned package.
internal sealed class WindowsAudioCaptureService : IAudioCaptureService
{
    private const string DeviceUnavailable = "Microphone unavailable. Check your device and Windows microphone privacy settings.";
    private readonly object _gate = new();
    private readonly WindowsAudioDeviceWatcher _watcher;
    private Recording? _recording;
    private bool _enabled;
    private bool _disposed;

    internal WindowsAudioCaptureService(WindowsAudioDeviceWatcher watcher)
    {
        _watcher = watcher;
        _watcher.Changed += OnDefaultChanged;
    }

    public bool IsSupported => OperatingSystem.IsWindows();
    public bool IsCapturing => Volatile.Read(ref _recording)?.Capture.CaptureState is CaptureState.Starting or CaptureState.Capturing;
    public event EventHandler<ReadOnlyMemory<byte>>? AudioChunkCaptured;
    public event EventHandler<string>? CaptureError;

    public bool TryStart(int targetSampleRate, out string? errorMessage)
    {
        errorMessage = null;
        if (!OperatingSystem.IsWindows() || targetSampleRate != IAudioCaptureService.DefaultSampleRate)
        {
            errorMessage = DeviceUnavailable;
            return false;
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _enabled = true;
            _watcher.EnsureStarted();
            errorMessage = Rebind(recovering: false);
            _enabled = errorMessage is null;
            return _enabled;
        }
    }

    private string? Rebind(bool recovering)
    {
        MMDevice? candidate = null;
        WasapiCapture? capture = null;
        var replacing = false;
        try
        {
            candidate = WindowsAudioDeviceWatcher.ResolveDefault(DataFlow.Capture, voiceCallMode: true);
            var id = candidate?.ID;
            if (_recording is { } current && !AudioEndpointRolePolicy.RequiresRebind(current.EndpointId, id))
            {
                return null;
            }

            replacing = true;
            ReleaseRecording();
            if (candidate is null || id is null)
            {
                return recovering ? null : DeviceUnavailable;
            }

            capture = new WasapiCapture(candidate, useEventSync: false, audioBufferMillisecondsLength: 40);
            var recording = new Recording(candidate, id, capture, IAudioCaptureService.DefaultSampleRate, Publish);
            capture.DataAvailable += OnAudioAvailable;
            capture.RecordingStopped += OnRecordingStopped;
            Volatile.Write(ref _recording, recording);
            candidate = null;
            capture = null;
            recording.Capture.StartRecording();
            return null;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (!replacing && IsCapturing)
            {
                return null;
            }

            ReleaseRecording();
            return recovering && error.HResult == WindowsAudioDeviceWatcher.DeviceInvalidated ? null : DescribeError(error);
        }
        finally
        {
            DisposeCapture(capture, candidate);
        }
    }

    private void OnDefaultChanged(object? sender, EventArgs e)
    {
        string? failure = null;
        lock (_gate)
        {
            if (_enabled)
            {
                failure = Rebind(recovering: true);
                _enabled = failure is null;
            }
        }

        if (failure is not null)
        {
            CaptureError?.Invoke(this, failure);
        }
    }

    private void OnAudioAvailable(object? sender, WaveInEventArgs args)
    {
        var recording = Volatile.Read(ref _recording);
        if (recording is not null && ReferenceEquals(sender, recording.Capture))
        {
            recording.Convert(args.Buffer.AsSpan(0, args.BytesRecorded));
        }
    }

    private void Publish(ReadOnlyMemory<byte> pcm) => AudioChunkCaptured?.Invoke(this, pcm);

    private void OnRecordingStopped(object? sender, StoppedEventArgs args)
    {
        // The callback may be on the WASAPI thread. Release hardware from a different thread.
        _ = Task.Run(() =>
        {
            lock (_gate)
            {
                if (_recording is null || !ReferenceEquals(sender, _recording.Capture))
                {
                    return;
                }

                ReleaseRecording();
                if (args.Exception?.HResult == WindowsAudioDeviceWatcher.DeviceInvalidated)
                {
                    _watcher.RefreshSoon();
                    return;
                }

                _enabled = false;
            }

            CaptureError?.Invoke(this, DescribeError(args.Exception));
        });
    }

    private static string DescribeError(Exception? error) =>
        error is UnauthorizedAccessException || error?.HResult == unchecked((int)0x80070005)
            ? "Windows denied microphone access. Check Windows microphone privacy settings."
            : DeviceUnavailable;

    public void Stop()
    {
        lock (_gate)
        {
            _enabled = false;
            ReleaseRecording();
        }
    }

    private void ReleaseRecording()
    {
        if (Interlocked.Exchange(ref _recording, null) is not { } recording)
        {
            return;
        }

        recording.Capture.DataAvailable -= OnAudioAvailable;
        recording.Capture.RecordingStopped -= OnRecordingStopped;
        DisposeCapture(recording.Capture, recording.Device);
    }

    private static void DisposeCapture(WasapiCapture? capture, MMDevice? device)
    {
        try
        {
            // Dispose stops recording and joins the capture thread before releasing the audio client.
            capture?.Dispose();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // An unplugged device can already have released the stream.
        }
        finally
        {
            device?.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _enabled = false;
            _watcher.Changed -= OnDefaultChanged;
            ReleaseRecording();
        }
    }

    private sealed class Recording
    {
        private readonly WdlResampler? _resampler;
        private readonly int _sourceRate;
        private readonly PcmSampleFormat _format;
        private readonly int _channels;
        private readonly int _frameBytes;
        private readonly float[] _input;
        private readonly float[] _output;
        private readonly byte[] _chunk;
        private readonly Action<ReadOnlyMemory<byte>> _publish;
        private int _inputFrames;
        private int _chunkBytes;
        private float? _previousHfpSample;

        public Recording(MMDevice device, string endpointId, WasapiCapture capture, int targetRate, Action<ReadOnlyMemory<byte>> publish)
        {
            Device = device;
            EndpointId = endpointId;
            Capture = capture;
            _publish = publish;
            var source = capture.WaveFormat;
            _format = (source.Encoding, source.BitsPerSample) switch
            {
                (WaveFormatEncoding.IeeeFloat, 32) => PcmSampleFormat.Float32,
                (WaveFormatEncoding.Pcm, 16) => PcmSampleFormat.Signed16,
                _ => throw new NotSupportedException("The microphone's PCM format is unsupported.")
            };
            _channels = source.Channels;
            _sourceRate = source.SampleRate;
            _frameBytes = PcmAudioResampler.BytesPerSample(_format) * _channels;
            _input = new float[Math.Max(1, source.SampleRate / 100)];
            _output = new float[targetRate / 100 + 8];
            _chunk = new byte[PcmAudioResampler.Pcm16MonoByteCount(targetRate, 60)];
            if (_sourceRate is not (8000 or 16000))
            {
                _resampler = new WdlResampler();
                _resampler.SetMode(interp: true, filtercnt: 2, sinc: false);
                _resampler.SetFeedMode(wantInputDriven: true);
                _resampler.SetRates(_sourceRate, targetRate);
            }
        }

        public MMDevice Device { get; }
        public string EndpointId { get; }
        public WasapiCapture Capture { get; }

        public void Convert(ReadOnlySpan<byte> bytes)
        {
            while (bytes.Length >= _frameBytes)
            {
                var frames = PcmAudioResampler.DownmixToMono(bytes, _input.AsSpan(_inputFrames), _channels, _format);
                _inputFrames += frames;
                bytes = bytes[(frames * _frameBytes)..];
                if (_inputFrames < _input.Length)
                {
                    continue;
                }

                var produced = ResampleBlock();
                _inputFrames = 0;
                var samples = _output.AsSpan(0, produced);
                while (!samples.IsEmpty)
                {
                    var written = PcmAudioResampler.WritePcm16(samples, _chunk.AsSpan(_chunkBytes));
                    _chunkBytes += written;
                    samples = samples[(written / sizeof(short))..];
                    if (_chunkBytes == _chunk.Length)
                    {
                        _publish(_chunk);
                        _chunkBytes = 0;
                    }
                }
            }
        }

        private int ResampleBlock()
        {
            if (_resampler is null)
            {
                return PcmAudioResampler.ResampleHfpTo16Khz(_input, _output, _sourceRate, ref _previousHfpSample);
            }

            var admitted = _resampler.ResamplePrepare(_inputFrames, 1, out var input);
            _input.AsSpan(0, admitted).CopyTo(input);
            return _resampler.ResampleOut(_output, admitted, _output.Length, 1);
        }
    }
}
#pragma warning restore CS0618
