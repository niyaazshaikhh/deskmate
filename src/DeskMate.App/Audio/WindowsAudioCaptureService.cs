using System.Runtime.InteropServices;
using DeskMate.Application.Audio;
using NAudio.CoreAudioApi;
using NAudio.Dsp;
using NAudio.Wave;

namespace DeskMate.App.Audio;

#pragma warning disable CS0618 // Milestone 5 uses the WasapiCapture API from the pinned package.
public sealed class WindowsAudioCaptureService : IAudioCaptureService
{
    private const string DeviceUnavailable = "Microphone unavailable. Check your device and Windows microphone privacy settings.";
    private readonly object _gate = new();
    private Recording? _recording;
    private bool _disposed;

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
            StopCore();
            MMDevice? device = null;
            WasapiCapture? capture = null;
            try
            {
                device = WasapiCapture.GetDefaultCaptureDevice();
                capture = new WasapiCapture(device, useEventSync: false, audioBufferMillisecondsLength: 40);
                var recording = new Recording(device, capture, targetSampleRate, Publish);
                capture.DataAvailable += OnAudioAvailable;
                capture.RecordingStopped += OnRecordingStopped;
                Volatile.Write(ref _recording, recording);
                capture.StartRecording();
                return true;
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                if (_recording is not null)
                {
                    StopCore();
                }
                else
                {
                    try { capture?.Dispose(); }
                    finally { device?.Dispose(); }
                }

                errorMessage = DescribeError(error);
                return false;
            }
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

                StopCore();
            }

            CaptureError?.Invoke(this, DescribeError(args.Exception));
        });
    }

    private static string DescribeError(Exception? error) =>
        error is UnauthorizedAccessException || error is COMException { HResult: unchecked((int)0x80070005) }
            ? "Windows denied microphone access. Check Windows microphone privacy settings."
            : DeviceUnavailable;

    public void Stop()
    {
        lock (_gate)
        {
            StopCore();
        }
    }

    private void StopCore()
    {
        if (Interlocked.Exchange(ref _recording, null) is not { } recording)
        {
            return;
        }

        recording.Capture.DataAvailable -= OnAudioAvailable;
        recording.Capture.RecordingStopped -= OnRecordingStopped;
        try
        {
            // Dispose stops recording and joins the capture thread before releasing the audio client.
            recording.Capture.Dispose();
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // An unplugged device can already have released the stream.
        }
        finally
        {
            recording.Device.Dispose();
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            StopCore();
        }
    }

    private sealed class Recording
    {
        private readonly WdlResampler _resampler = new();
        private readonly PcmSampleFormat _format;
        private readonly int _channels;
        private readonly int _frameBytes;
        private readonly float[] _input;
        private readonly float[] _output;
        private readonly byte[] _chunk;
        private readonly Action<ReadOnlyMemory<byte>> _publish;
        private int _inputFrames;
        private int _chunkBytes;

        public Recording(MMDevice device, WasapiCapture capture, int targetRate, Action<ReadOnlyMemory<byte>> publish)
        {
            Device = device;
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
            _frameBytes = PcmAudioResampler.BytesPerSample(_format) * _channels;
            _input = new float[Math.Max(1, source.SampleRate / 100)];
            _output = new float[targetRate / 100 + 8];
            _chunk = new byte[PcmAudioResampler.Pcm16MonoByteCount(targetRate, 60)];
            _resampler.SetMode(interp: true, filtercnt: 2, sinc: false);
            _resampler.SetFeedMode(wantInputDriven: true);
            _resampler.SetRates(source.SampleRate, targetRate);
        }

        public MMDevice Device { get; }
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

                var admitted = _resampler.ResamplePrepare(_inputFrames, 1, out var input);
                _input.AsSpan(0, admitted).CopyTo(input);
                _inputFrames = 0;
                var produced = _resampler.ResampleOut(_output, admitted, _output.Length, 1);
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
    }
}
#pragma warning restore CS0618
