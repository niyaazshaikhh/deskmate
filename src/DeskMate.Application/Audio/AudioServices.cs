namespace DeskMate.Application.Audio;

public interface IAudioPlaybackService : IDisposable
{
    bool IsSupported { get; }
    bool IsPlaying { get; }
    bool IsActivelyPlayingAudio { get; }
    void Start(int sampleRate = 24000, int bitsPerSample = 16, int channels = 1);
    void SetVoiceCallMode(bool micActive);
    void EnqueuePcm(ReadOnlySpan<byte> pcmBytes, int sampleRate = 24000);
    void ClearBuffer();
    void Stop();
}

public interface IAudioCaptureService : IDisposable
{
    const int DefaultSampleRate = 16000;
    bool IsSupported { get; }
    bool IsCapturing { get; }
    /// <summary>Signed 16-bit little-endian mono PCM. The memory is valid for the duration of the callback.</summary>
    event EventHandler<ReadOnlyMemory<byte>>? AudioChunkCaptured;
    event EventHandler<string>? CaptureError;
    bool TryStart(out string? errorMessage) => TryStart(DefaultSampleRate, out errorMessage);
    bool TryStart(int targetSampleRate, out string? errorMessage);
    void Stop();
}

public sealed class MockAudioPlaybackService(bool isSupported = true) : IAudioPlaybackService
{
    public bool IsSupported => isSupported;
    public bool IsPlaying { get; private set; }
    public bool IsActivelyPlayingAudio => IsPlaying && BufferedBytes > 0;
    public bool VoiceCallMode { get; private set; }
    public int BufferedBytes { get; private set; }
    public int ClearCount { get; private set; }

    public void Start(int sampleRate = 24000, int bitsPerSample = 16, int channels = 1) => IsPlaying = IsSupported;
    public void SetVoiceCallMode(bool micActive) => VoiceCallMode = micActive;

    public void EnqueuePcm(ReadOnlySpan<byte> pcmBytes, int sampleRate = 24000)
    {
        if (IsPlaying)
        {
            BufferedBytes += pcmBytes.Length & ~1;
        }
    }

    public void ClearBuffer()
    {
        BufferedBytes = 0;
        ClearCount++;
    }

    public void Stop()
    {
        ClearBuffer();
        IsPlaying = false;
        VoiceCallMode = false;
    }

    public void Dispose() => Stop();
}

public sealed class MockAudioCaptureService(bool isSupported = true, string? startFailure = null) : IAudioCaptureService
{
    public bool IsSupported => isSupported;
    public bool IsCapturing { get; private set; }
    public int StartAttempts { get; private set; }
    public event EventHandler<ReadOnlyMemory<byte>>? AudioChunkCaptured;
    public event EventHandler<string>? CaptureError;

    public bool TryStart(int targetSampleRate, out string? errorMessage)
    {
        StartAttempts++;
        errorMessage = IsSupported ? startFailure : "Microphone capture is unavailable.";
        return IsCapturing = errorMessage is null;
    }

    public void Publish(ReadOnlyMemory<byte> pcm)
    {
        if (IsCapturing)
        {
            AudioChunkCaptured?.Invoke(this, pcm);
        }
    }

    public void ReportError(string message)
    {
        Stop();
        CaptureError?.Invoke(this, message);
    }

    public void Stop() => IsCapturing = false;

    public void Dispose() => Stop();
}
