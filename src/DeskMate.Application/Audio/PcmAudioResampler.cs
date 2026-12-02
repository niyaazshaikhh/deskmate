using System.Buffers.Binary;

namespace DeskMate.Application.Audio;

public enum PcmSampleFormat
{
    Signed16,
    Float32
}

/// <summary>Span-based native PCM conversion before and after the platform's sample-rate converter.</summary>
public static class PcmAudioResampler
{
    public static int Pcm16MonoByteCount(int sampleRate, int milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(sampleRate);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(milliseconds);
        return checked((int)((long)sampleRate * milliseconds / 1000 * sizeof(short)));
    }

    public static int BytesPerSample(PcmSampleFormat format) => format switch
    {
        PcmSampleFormat.Signed16 => 2,
        PcmSampleFormat.Float32 => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(format))
    };

    public static int DownmixToMono(ReadOnlySpan<byte> source, Span<float> destination, int channels, PcmSampleFormat format)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(channels);
        var sampleBytes = BytesPerSample(format);
        var frameBytes = checked(sampleBytes * channels);
        var frames = Math.Min(destination.Length, source.Length / frameBytes);
        for (var frame = 0; frame < frames; frame++)
        {
            var samples = source.Slice(frame * frameBytes, frameBytes);
            double sum = 0;
            for (var channel = 0; channel < channels; channel++)
            {
                var sample = samples[(channel * sampleBytes)..];
                var value = format == PcmSampleFormat.Float32
                    ? BinaryPrimitives.ReadSingleLittleEndian(sample)
                    : BinaryPrimitives.ReadInt16LittleEndian(sample) / 32768f;
                sum += Normalize(value);
            }

            destination[frame] = (float)(sum / channels);
        }

        return frames;
    }

    public static int WritePcm16(ReadOnlySpan<float> source, Span<byte> destination)
    {
        var samples = Math.Min(source.Length, destination.Length / sizeof(short));
        for (var index = 0; index < samples; index++)
        {
            var scaled = (int)Math.Round(Normalize(source[index]) * 32768);
            BinaryPrimitives.WriteInt16LittleEndian(destination[(index * sizeof(short))..],
                (short)Math.Clamp(scaled, short.MinValue, short.MaxValue));
        }

        return samples * sizeof(short);
    }

    /// <summary>Converts a downmixed HFP block to 16 kHz and preserves interpolation across blocks.</summary>
    public static int ResampleHfpTo16Khz(ReadOnlySpan<float> source, Span<float> destination, int sourceRate, ref float? previous)
    {
        if (sourceRate == 16000)
        {
            source.CopyTo(destination);
            return source.Length;
        }

        ArgumentOutOfRangeException.ThrowIfNotEqual(sourceRate, 8000);
        var outputLength = checked(source.Length * 2);
        var output = destination[..outputLength];
        for (var index = 0; index < source.Length; index++)
        {
            var current = source[index];
            output[index * 2] = ((previous ?? current) + current) * 0.5f;
            output[index * 2 + 1] = current;
            previous = current;
        }

        return outputLength;
    }

    private static float Normalize(float sample) => float.IsFinite(sample) ? Math.Clamp(sample, -1f, 1f) : 0f;
}
