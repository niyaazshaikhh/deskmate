using DeskMate.Application.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeskMate.App.Audio;

#pragma warning disable CS0618 // Milestone 5 uses the WasapiOut API from the pinned package.
public sealed class WindowsAudioPlaybackService : IAudioPlaybackService
{
    private readonly object _gate = new();
    private MMDevice? _device;
    private WasapiOut? _player;
    private BufferedWaveProvider? _buffer;
    private bool _disposed;

    public bool IsSupported => OperatingSystem.IsWindows();
    public bool IsPlaying
    {
        get
        {
            lock (_gate)
            {
                return _player?.PlaybackState == PlaybackState.Playing;
            }
        }
    }

    public void Start(int sampleRate = 24000, int bitsPerSample = 16, int channels = 1)
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            StopCore();
            try
            {
                using var devices = new MMDeviceEnumerator();
                _device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Console);
                _player = new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: true, latency: 80);
                _buffer = new BufferedWaveProvider(new WaveFormat(sampleRate, bitsPerSample, channels), TimeSpan.FromSeconds(10))
                {
                    ReadFully = true,
                    DiscardOnBufferOverflow = true
                };
                _player.Init(_buffer);
                _player.PlaybackStopped += OnPlaybackStopped;
                _player.Play();
            }
            catch (Exception error) when (error is not OutOfMemoryException)
            {
                StopCore();
            }
        }
    }

    private void OnPlaybackStopped(object? sender, StoppedEventArgs args)
    {
        if (args.Exception is null)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            lock (_gate)
            {
                if (ReferenceEquals(sender, _player))
                {
                    StopCore();
                }
            }
        });
    }

    public void EnqueuePcm(ReadOnlySpan<byte> pcmBytes, int sampleRate = 24000)
    {
        if (sampleRate is < 8000 or > 48000 || pcmBytes.Length < sizeof(short))
        {
            return;
        }

        lock (_gate)
        {
            if (_buffer is not { } buffer || _player?.PlaybackState != PlaybackState.Playing)
            {
                return;
            }

            if (sampleRate != buffer.WaveFormat.SampleRate)
            {
                Start(sampleRate, buffer.WaveFormat.BitsPerSample, buffer.WaveFormat.Channels);
            }

            if (_buffer is { } current)
            {
                var aligned = pcmBytes.Length - pcmBytes.Length % current.WaveFormat.BlockAlign;
                current.AddSamples(pcmBytes[..aligned]);
            }
        }
    }

    public void ClearBuffer()
    {
        lock (_gate)
        {
            _buffer?.ClearBuffer();
            if (_player?.PlaybackState == PlaybackState.Playing)
            {
                try
                {
                    // Stop resets WASAPI's endpoint buffer as well as our own queue.
                    _player.Stop();
                    _player.Play();
                }
                catch (Exception error) when (error is not OutOfMemoryException)
                {
                    StopCore();
                }
            }
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            StopCore();
        }
    }

    private void StopCore()
    {
        _buffer?.ClearBuffer();
        _buffer = null;
        try
        {
            if (_player is { } player)
            {
                player.PlaybackStopped -= OnPlaybackStopped;
                player.Dispose();
            }
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            // The endpoint can already be gone.
        }
        finally
        {
            _player = null;
            _device?.Dispose();
            _device = null;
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
}
#pragma warning restore CS0618
