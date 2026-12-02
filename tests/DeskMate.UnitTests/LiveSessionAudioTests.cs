using System.Buffers.Binary;
using System.Threading.Channels;
using DeskMate.Application.Audio;
using DeskMate.Application.Capture;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class LiveSessionAudioTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(3);

    [Fact]
    public async Task PlaybackClearsForNewPromptInterruptionAndSessionStop()
    {
        var guard = new CaptureScopeGuard();
        await using var screen = new MockScreenCaptureService(guard);
        using var playback = new MockAudioPlaybackService();
        using var microphone = new MockAudioCaptureService();
        var provider = new AudioTestClient();
        var live = new LiveModelSession(provider, "Test provider", playback, microphone);
        await StartAsync(screen);
        live.StartForwarding(screen);
        try
        {
            Assert.True(playback.IsPlaying);
            provider.Publish(new ModelAudioChunkEvent(new byte[] { 1, 2 }, 24000));
            provider.Publish(new ModelTurnCompletedEvent());
            provider.Publish(new ModelInteractionStatusEvent(ModelInteractionStatus.Idle));
            await WaitForReceiveAsync(live, provider, "one");
            Assert.Equal(2, playback.BufferedBytes);
            Assert.Equal(0, playback.ClearCount);
            Assert.True(live.TrySendPrompt("text question"));
            Assert.Equal(0, playback.BufferedBytes);
            Assert.Equal("text question", await provider.Text.Reader.ReadAsync(Token).AsTask().WaitAsync(Timeout, Token));

            provider.Publish(new ModelAudioChunkEvent(new byte[] { 3, 4 }, 24000));
            provider.Publish(new ModelTurnInterruptedEvent());
            await WaitForReceiveAsync(live, provider, "two");
            Assert.Equal(0, playback.BufferedBytes);
            Assert.Equal(2, playback.ClearCount);

            provider.Publish(new ModelAudioChunkEvent(new byte[] { 5, 6 }, 24000));
            await WaitForReceiveAsync(live, provider, "three");
            Assert.Equal(2, playback.BufferedBytes);
        }
        finally
        {
            await live.StopAsync();
        }

        Assert.False(playback.IsPlaying);
        Assert.Equal(0, playback.BufferedBytes);
        Assert.Equal(0, microphone.StartAttempts);
    }

    [Fact]
    public async Task MicrophoneStartsOnlyByOptInAndStopsOnMuteOrSourceLoss()
    {
        await using var screen = new MockScreenCaptureService(new CaptureScopeGuard());
        using var playback = new MockAudioPlaybackService();
        using var microphone = new MockAudioCaptureService();
        var provider = new AudioTestClient();
        var live = new LiveModelSession(provider, "Test provider", playback, microphone);
        live.SetMicrophoneEnabled(true);
        Assert.Equal(0, microphone.StartAttempts);
        await StartAsync(screen);
        live.StartForwarding(screen);
        try
        {
            Assert.False(live.GetAudioSnapshot().MicrophoneEnabled);
            microphone.Publish(new byte[] { 9, 10 });
            Assert.False(provider.Audio.Reader.TryRead(out _));

            live.SetMicrophoneEnabled(true);
            Assert.True(live.GetAudioSnapshot().MicrophoneEnabled);
            Assert.True(microphone.IsCapturing);
            Assert.True(playback.VoiceCallMode);
            byte[] borrowedBuffer = [1, 2];
            microphone.Publish(borrowedBuffer);
            borrowedBuffer[0] = 99;
            var sent = await provider.Audio.Reader.ReadAsync(Token).AsTask().WaitAsync(Timeout, Token);
            Assert.Equal(new byte[] { 1, 2 }, sent.Bytes);
            Assert.Equal("audio/pcm;rate=16000", sent.Mime);

            live.SetMicrophoneEnabled(false);
            Assert.False(microphone.IsCapturing);
            Assert.False(playback.VoiceCallMode);
            microphone.Publish(new byte[] { 3, 4 });
            Assert.False(provider.Audio.Reader.TryRead(out _));

            live.SetMicrophoneEnabled(true);
            Assert.True(microphone.IsCapturing);
            screen.CloseTarget();
            Assert.False(microphone.IsCapturing);
            Assert.False(playback.IsPlaying);
            Assert.False(live.GetAudioSnapshot().MicrophoneEnabled);
            Assert.False(live.GetAudioSnapshot().CanEnableMicrophone);
        }
        finally
        {
            await live.StopAsync();
        }
    }

    [Fact]
    public async Task PlaybackSuppressesEchoWhileTheMicrophoneStaysOpenAndNewPromptResetsTheGate()
    {
        await using var screen = new MockScreenCaptureService(new CaptureScopeGuard());
        using var playback = new MockAudioPlaybackService();
        using var microphone = new MockAudioCaptureService();
        var provider = new AudioTestClient();
        var live = new LiveModelSession(provider, "Test provider", playback, microphone);
        await StartAsync(screen);
        live.StartForwarding(screen);
        try
        {
            live.SetMicrophoneEnabled(true);
            provider.Publish(new ModelAudioChunkEvent(new byte[] { 1, 2 }, 24000));
            await WaitForReceiveAsync(live, provider, "playing");
            microphone.Publish(new byte[] { 3, 4 });
            Assert.True(microphone.IsCapturing);
            Assert.True(playback.VoiceCallMode);

            Assert.True(live.TrySendPrompt("new question"));
            microphone.Publish(new byte[] { 5, 6 });
            var sent = await provider.Audio.Reader.ReadAsync(Token).AsTask().WaitAsync(Timeout, Token);
            Assert.Equal(new byte[] { 5, 6 }, sent.Bytes);
            Assert.Equal(1, microphone.StartAttempts);
        }
        finally
        {
            await live.StopAsync();
        }
    }

    [Fact]
    public async Task MicrophoneDenialAndMissingSpeakerKeepTextAndScreenActive()
    {
        await using var screen = new MockScreenCaptureService(new CaptureScopeGuard());
        using var playback = new MockAudioPlaybackService(isSupported: false);
        using var microphone = new MockAudioCaptureService(startFailure: "Windows denied microphone access.");
        var provider = new AudioTestClient();
        var live = new LiveModelSession(provider, "Test provider", playback, microphone);
        await StartAsync(screen);
        live.StartForwarding(screen);
        try
        {
            live.SetMicrophoneEnabled(true);
            var audio = live.GetAudioSnapshot();
            Assert.Equal(1, microphone.StartAttempts);
            Assert.True(audio.PlaybackUnavailable);
            Assert.False(audio.MicrophoneEnabled);
            Assert.False(microphone.IsCapturing);
            Assert.Equal("Windows denied microphone access.", audio.MicrophoneNotice);
            Assert.True(screen.IsCapturing);
            Assert.True(live.TrySendPrompt("still active"));
            await WaitForReceiveAsync(live, provider, "text still works");
        }
        finally
        {
            await live.StopAsync();
        }
    }

    [Fact]
    public async Task MutingDropsBackloggedAudioWithoutSuppressingNewPrompt()
    {
        await using var screen = new MockScreenCaptureService(new CaptureScopeGuard());
        using var microphone = new MockAudioCaptureService();
        var firstWrite = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var provider = new AudioTestClient
        {
            WaitForAudioWrite = async ct =>
            {
                firstWrite.TrySetResult();
                await Task.Delay(System.Threading.Timeout.InfiniteTimeSpan, ct);
            }
        };
        var live = new LiveModelSession(provider, "Test provider", audioCapture: microphone);
        await StartAsync(screen);
        live.StartForwarding(screen);
        try
        {
            live.SetMicrophoneEnabled(true);
            microphone.Publish(new byte[] { 1, 0 });
            await firstWrite.Task.WaitAsync(Timeout, Token);
            for (byte sample = 2; sample < 10; sample++)
            {
                microphone.Publish(new byte[] { sample, 0 });
            }

            live.SetMicrophoneEnabled(false);
            Assert.True(live.TrySendPrompt("keep sending text"));
            Assert.Equal("keep sending text", await provider.Text.Reader.ReadAsync(Token).AsTask().WaitAsync(Timeout, Token));
        }
        finally
        {
            await live.StopAsync();
        }

        Assert.False(provider.Audio.Reader.TryRead(out _));
    }

    [Fact]
    public void DownmixAndPcmEncodingUseOnlyCompleteSamples()
    {
        Span<byte> input = stackalloc byte[17];
        BinaryPrimitives.WriteSingleLittleEndian(input, 1f);
        BinaryPrimitives.WriteSingleLittleEndian(input[4..], -0.5f);
        BinaryPrimitives.WriteSingleLittleEndian(input[8..], float.NaN);
        BinaryPrimitives.WriteSingleLittleEndian(input[12..], -1f);
        Span<float> mono = stackalloc float[2];
        Assert.Equal(2, PcmAudioResampler.DownmixToMono(input, mono, 2, PcmSampleFormat.Float32));
        Assert.Equal(0.25f, mono[0]);
        Assert.Equal(-0.5f, mono[1]);
        Assert.Equal(0, PcmAudioResampler.DownmixToMono([], mono, 2, PcmSampleFormat.Signed16));
        Assert.Equal(1, PcmAudioResampler.DownmixToMono([0, 64, 0, 192, 255], mono, 2, PcmSampleFormat.Signed16));
        Assert.Equal(0f, mono[0]);

        Span<byte> output = [0, 0, 0, 0, 255];
        Assert.Equal(4, PcmAudioResampler.WritePcm16([-1f, 1f, 0f], output));
        Assert.Equal(short.MinValue, BinaryPrimitives.ReadInt16LittleEndian(output));
        Assert.Equal(short.MaxValue, BinaryPrimitives.ReadInt16LittleEndian(output[2..]));
        Assert.Equal(255, output[4]);
        Assert.Equal(1920, PcmAudioResampler.Pcm16MonoByteCount(16000, 60));
    }

    private static Task StartAsync(MockScreenCaptureService screen) =>
        screen.StartAsync(new CaptureStartOptions(CaptureSource.FullScreen, 0, 0, TimeSpan.FromSeconds(1)), Token);

    private static async Task WaitForReceiveAsync(LiveModelSession live, AudioTestClient provider, string text)
    {
        provider.Publish(new ModelTextDeltaEvent(text));
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(Token);
        deadline.CancelAfter(Timeout);
        while (!live.GetReplySnapshot().Text.EndsWith(text, StringComparison.Ordinal))
        {
            await Task.Delay(10, deadline.Token);
        }
    }

    private sealed class AudioTestClient : IModelSessionClient
    {
        private readonly Channel<ModelSessionEvent> _events = Channel.CreateUnbounded<ModelSessionEvent>();
        public Channel<(byte[] Bytes, string Mime)> Audio { get; } = Channel.CreateUnbounded<(byte[], string)>();
        public Channel<string> Text { get; } = Channel.CreateUnbounded<string>();
        public Func<CancellationToken, Task>? WaitForAudioWrite { get; init; }
        public ModelInteractionStatus InteractionStatus => ModelInteractionStatus.Idle;
        public void Publish(ModelSessionEvent item) => _events.Writer.TryWrite(item);
        public Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SendTextAsync(string text, bool interruptActiveGeneration = false, CancellationToken cancellationToken = default) =>
            Text.Writer.WriteAsync(text, cancellationToken).AsTask();
        public Task SendScreenFrameAsync(ReadOnlyMemory<byte> encodedImage, string mimeType, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public async Task SendAudioChunkAsync(ReadOnlyMemory<byte> pcmBytes, string mimeType, CancellationToken cancellationToken = default)
        {
            if (WaitForAudioWrite is not null)
            {
                await WaitForAudioWrite(cancellationToken);
            }

            await Audio.Writer.WriteAsync((pcmBytes.ToArray(), mimeType), cancellationToken);
        }

        public IAsyncEnumerable<ModelSessionEvent> ReceiveEventsAsync(CancellationToken cancellationToken = default) =>
            _events.Reader.ReadAllAsync(cancellationToken);
        public Task DisconnectAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
