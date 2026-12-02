using System.Buffers.Binary;
using DeskMate.Application.Audio;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class AudioRoutingTests
{
    [Fact]
    public void EchoGateStopsForwardingUntilFourHundredMillisecondsAfterDrain()
    {
        var clock = new ManualAudioClock();
        var gate = new EchoSuppressionGate(clock);
        Assert.False(gate.ShouldSuppress(false));
        Assert.True(gate.ShouldSuppress(true));
        clock.Advance(500);
        Assert.True(gate.ShouldSuppress(true));
        Assert.True(gate.ShouldSuppress(false));
        clock.Advance(399);
        Assert.True(gate.ShouldSuppress(false));
        clock.Advance(1);
        Assert.False(gate.ShouldSuppress(false));

        Assert.True(gate.ShouldSuppress(true));
        Assert.True(gate.ShouldSuppress(false));
        gate.Reset();
        Assert.False(gate.ShouldSuppress(false));
    }

    [Fact]
    public void EndpointRolesFollowTheMicrophoneAndSkipTheSameResolvedEndpoint()
    {
        Assert.Equal(new[] { AudioEndpointRole.Multimedia, AudioEndpointRole.Console, AudioEndpointRole.Communications },
            AudioEndpointRolePolicy.GetPriority(false).ToArray());
        Assert.Equal(new[] { AudioEndpointRole.Communications, AudioEndpointRole.Multimedia, AudioEndpointRole.Console },
            AudioEndpointRolePolicy.GetPriority(true).ToArray());
        Assert.False(AudioEndpointRolePolicy.RequiresRebind("Headset", "headset"));
        Assert.True(AudioEndpointRolePolicy.RequiresRebind("speakers", "headset"));
        Assert.True(AudioEndpointRolePolicy.RequiresRebind("headset", null));
        Assert.True(AudioEndpointRolePolicy.RequiresRebind(null, "speakers"));
    }

    [Fact]
    public void DefaultRoleNotificationBurstCausesOneRebindAfterTheQuietPeriod()
    {
        var clock = new ManualAudioClock();
        var rebinds = 0;
        using var debounce = new AudioEndpointChangeDebouncer(() => rebinds++, clock);
        debounce.Notify();
        clock.Advance(30);
        debounce.Notify();
        clock.Advance(30);
        debounce.Notify();
        clock.Advance(199);
        Assert.Equal(0, rebinds);
        clock.Advance(1);
        clock.Advance(500);
        Assert.Equal(1, rebinds);

        debounce.Notify();
        debounce.Dispose();
        clock.Advance(300);
        Assert.Equal(1, rebinds);
    }

    [Theory]
    [InlineData(8000, PcmSampleFormat.Signed16)]
    [InlineData(8000, PcmSampleFormat.Float32)]
    [InlineData(16000, PcmSampleFormat.Signed16)]
    [InlineData(16000, PcmSampleFormat.Float32)]
    public void BluetoothMonoBlocksProduceAlignedSixteenKhzPcm(int rate, PcmSampleFormat format)
    {
        var frames = rate / 100;
        var sampleBytes = PcmAudioResampler.BytesPerSample(format);
        var native = new byte[frames * sampleBytes];
        for (var index = 0; index < frames; index++)
        {
            var sample = native.AsSpan(index * sampleBytes);
            if (format == PcmSampleFormat.Float32)
            {
                BinaryPrimitives.WriteSingleLittleEndian(sample, 0.5f);
            }
            else
            {
                BinaryPrimitives.WriteInt16LittleEndian(sample, 16384);
            }
        }

        Span<float> mono = stackalloc float[frames];
        Span<float> resampled = stackalloc float[160];
        Span<byte> pcm = stackalloc byte[320];
        float? previous = null;
        Assert.Equal(frames, PcmAudioResampler.DownmixToMono(native, mono, 1, format));
        Assert.Equal(160, PcmAudioResampler.ResampleHfpTo16Khz(mono, resampled, rate, ref previous));
        Assert.Equal(320, PcmAudioResampler.WritePcm16(resampled, pcm));
        Assert.Equal(16384, BinaryPrimitives.ReadInt16LittleEndian(pcm));
        Assert.Equal(16384, BinaryPrimitives.ReadInt16LittleEndian(pcm[^2..]));
    }

    [Fact]
    public void NarrowbandInterpolationUsesThePreviousBlock()
    {
        float? previous = null;
        Span<float> output = stackalloc float[2];
        PcmAudioResampler.ResampleHfpTo16Khz([-0.5f], output, 8000, ref previous);
        PcmAudioResampler.ResampleHfpTo16Khz([0.5f], output, 8000, ref previous);
        Assert.Equal(0, output[0]);
        Assert.Equal(0.5f, output[1]);
    }

    private sealed class ManualAudioClock : TimeProvider
    {
        private long _milliseconds;
        private ManualTimer? _timer;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => _milliseconds;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            _timer = new ManualTimer(this, callback, state);
            _timer.Change(dueTime, period);
            return _timer;
        }

        public void Advance(long milliseconds)
        {
            _milliseconds += milliseconds;
            _timer?.RunDue();
        }

        private sealed class ManualTimer(ManualAudioClock clock, TimerCallback callback, object? state) : ITimer
        {
            private long? _due;
            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                _due = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetTimestamp() + (long)dueTime.TotalMilliseconds;
                return true;
            }

            public void RunDue()
            {
                if (_due is { } due && clock.GetTimestamp() >= due)
                {
                    _due = null;
                    callback(state);
                }
            }

            public void Dispose() => _due = null;

            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
