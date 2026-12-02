using DeskMate.Application.Audio;
using NAudio.CoreAudioApi;
using NAudio.Wave;

namespace DeskMate.App.Audio;

#pragma warning disable CS0618 // Milestone 5 uses the WasapiOut API from the pinned package.
internal sealed class WindowsAudioPlaybackService : IAudioPlaybackService
{
    private readonly object _gate = new();
    private readonly WindowsAudioDeviceWatcher _watcher;
    private MMDevice? _device;
    private WasapiOut? _player;
    private BufferedWaveProvider? _buffer;
    private string? _endpointId;
    private bool _voiceCallMode;
    private bool _disposed;

    internal WindowsAudioPlaybackService(WindowsAudioDeviceWatcher watcher)
    {
        _watcher = watcher;
        _watcher.Changed += OnDefaultChanged;
    }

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

    public bool IsActivelyPlayingAudio
    {
        get
        {
            lock (_gate)
            {
                return _player?.PlaybackState == PlaybackState.Playing && _buffer?.BufferedBytes > 0;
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
            _watcher.EnsureStarted();
            CreateBuffer(sampleRate, bitsPerSample, channels);
            Rebind();
        }
    }

    public void SetVoiceCallMode(bool micActive)
    {
        lock (_gate)
        {
            if (_voiceCallMode != micActive)
            {
                _voiceCallMode = micActive;
                Rebind();
            }
        }
    }

    private void CreateBuffer(int sampleRate, int bitsPerSample, int channels) =>
        _buffer = new BufferedWaveProvider(new WaveFormat(sampleRate, bitsPerSample, channels), TimeSpan.FromSeconds(10))
        {
            ReadFully = true,
            DiscardOnBufferOverflow = true
        };

    private void OnDefaultChanged(object? sender, EventArgs e)
    {
        lock (_gate)
        {
            Rebind();
        }
    }

    private void Rebind()
    {
        if (_buffer is not { } buffer)
        {
            return;
        }

        MMDevice? candidate = null;
        var replacing = false;
        try
        {
            candidate = WindowsAudioDeviceWatcher.ResolveDefault(DataFlow.Render, _voiceCallMode);
            var endpointId = candidate?.ID;
            if (!AudioEndpointRolePolicy.RequiresRebind(_endpointId, endpointId))
            {
                return;
            }

            replacing = true;
            ReleasePlayer();
            if (candidate is null)
            {
                return;
            }

            _device = candidate;
            candidate = null;
            _player = new WasapiOut(_device, AudioClientShareMode.Shared, useEventSync: true, latency: 80);
            _player.Init(buffer);
            _player.PlaybackStopped += OnPlaybackStopped;
            _player.Play();
            _endpointId = endpointId;
        }
        catch (Exception error) when (error is not OutOfMemoryException)
        {
            if (replacing)
            {
                ReleasePlayer();
            }
        }
        finally
        {
            candidate?.Dispose();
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
                    ReleasePlayer();
                    if (args.Exception.HResult == WindowsAudioDeviceWatcher.DeviceInvalidated)
                    {
                        _watcher.RefreshSoon();
                    }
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
            if (_buffer is not { } buffer)
            {
                return;
            }

            if (sampleRate != buffer.WaveFormat.SampleRate)
            {
                if (buffer.BufferedBytes != 0)
                {
                    return;
                }

                ReleasePlayer();
                CreateBuffer(sampleRate, buffer.WaveFormat.BitsPerSample, buffer.WaveFormat.Channels);
                Rebind();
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
                    ReleasePlayer();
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
        _voiceCallMode = false;
        ReleasePlayer();
    }

    private void ReleasePlayer()
    {
        _endpointId = null;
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
            _watcher.Changed -= OnDefaultChanged;
            StopCore();
        }
    }
}
#pragma warning restore CS0618
