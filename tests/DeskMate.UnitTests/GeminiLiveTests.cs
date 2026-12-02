using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using DeskMate.App;
using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.Catalog;
using DeskMate.Application.Credentials;
using DeskMate.Application.History;
using DeskMate.Application.Hotkeys;
using DeskMate.Application.Providers;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using DeskMate.Providers.GeminiLive;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class GeminiLiveTests
{
    private const string ProviderId = "google-gemini";
    private const string ExtendedModel = "gemini-3.8-live-extended-thinking";
    private const string StandardModel = "gemini-3.8-live";
    private static string FixturePath => Path.Combine(AppContext.BaseDirectory, "Fixtures", "google-gemini.json");
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task ManifestRemovalRefreshesCatalogAndSelectedDefault()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(temp.FullName, "google-gemini.json");
            File.Copy(FixturePath, file);
            var loader = new LocalProviderManifestLoader(temp.FullName, new ProviderManifestValidator(CreateRegistry()));
            var catalog = new MockModelCatalogService(TimeSpan.Zero, localManifestLoader: loader);
            using var state = new MockUiStateStore(NullUserPreferencesStore.Instance, catalog, new InMemoryCredentialVault(),
                new InMemoryHistoryRepository());
            var provider = Assert.Single(state.Providers, item => item.Id == ProviderId);
            Assert.Equal(ProviderOrigin.LocalTesting, provider.Origin);
            var model = Assert.Single(state.InstalledModels, item => item.Model.Id == ExtendedModel);
            state.SetDefaultModelFromSettings(model.Id, null);
            Assert.Equal(model.Id, state.Settings.SelectedModelId);
            Assert.Throws<ArgumentException>(() => state.SetModelOption(model.Id, "thinkingLevel", "MINIMAL"));

            File.Delete(file);
            await catalog.RefreshCatalogAsync(Token);
            Assert.DoesNotContain(state.Providers, item => item.Id == ProviderId);
            Assert.DoesNotContain(state.InstalledModels, item => item.ProviderId == ProviderId);
            Assert.NotEqual(model.Id, state.Settings.SelectedModelId);
            Assert.NotNull(state.FindInstalledModel(state.Settings.SelectedModelId));
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

    [Fact]
    public void OversizeAndUnregisteredManifestsAreRejected()
    {
        var temp = Directory.CreateTempSubdirectory();
        try
        {
            var file = Path.Combine(temp.FullName, "google-gemini.json");
            File.Copy(FixturePath, file);
            var validator = new ProviderManifestValidator(CreateRegistry());
            Assert.Single(new LocalProviderManifestLoader(temp.FullName, validator).LoadProviders());
            var unregistered = new ProviderManifestValidator(new ModelProtocolAdapterRegistry());
            Assert.Empty(new LocalProviderManifestLoader(temp.FullName, unregistered).LoadProviders());

            using (var output = File.OpenWrite(file))
            {
                output.SetLength(ProviderManifestValidator.MaxManifestBytes + 1L);
            }

            Assert.Empty(new LocalProviderManifestLoader(temp.FullName, validator).LoadProviders());
        }
        finally
        {
            temp.Delete(recursive: true);
        }
    }

#if !DEBUG
    [Fact]
    public void ReleaseDefaultCatalogExcludesGeminiEvenThoughAdapterIsAvailableToTests()
    {
        var guard = new CaptureScopeGuard();
        using var services = new AppServices(preferencesStore: NullUserPreferencesStore.Instance,
            globalHotkeyService: NullGlobalHotkeyService.Instance, captureScopeGuard: guard,
            windowPickerService: new MockWindowPickerService(scopeGuard: guard),
            credentialVault: new InMemoryCredentialVault(), historyRepository: new InMemoryHistoryRepository(),
            screenCaptureService: new MockScreenCaptureService(guard));
        Assert.DoesNotContain(services.ModelCatalogService.InstalledProviders, provider => provider.Id == ProviderId);
        Assert.False(services.ProtocolAdapterRegistry.TryResolve(GeminiLiveBidiAdapter.ProtocolId, out _));
    }
#endif

    [Theory]
    [InlineData(ExtendedModel, "low")]
    [InlineData(ExtendedModel, "medium")]
    [InlineData(ExtendedModel, "high")]
    [InlineData(StandardModel, null)]
    public async Task SetupAndRealtimePayloadsMatchWireContract(string modelId, string? level)
    {
        var transport = new FakeTransport();
        transport.Enqueue("""{"setupComplete":{}}""", splitAt: 6);
        await using var client = new GeminiLiveBidiAdapter(() => transport).CreateSessionClient();
        await client.ConnectAsync(CreateRequest(modelId, level), Token);
        await client.SendScreenFrameAsync(new byte[] { 255, 216, 1, 255, 217 }, "image/jpeg", Token);
        await client.SendTextAsync("What should I review here?", cancellationToken: Token);
        await client.SendAudioChunkAsync(new byte[] { 1, 2, 3, 4 }, "audio/pcm;rate=16000", Token);

        using var setupJson = JsonDocument.Parse(transport.Sent[0]);
        var setup = setupJson.RootElement.GetProperty("setup");
        Assert.Equal("models/" + modelId, setup.GetProperty("model").GetString());
        var config = setup.GetProperty("generationConfig");
        Assert.Equal("AUDIO", Assert.Single(config.GetProperty("responseModalities").EnumerateArray()).GetString());
        Assert.Empty(setup.GetProperty("outputAudioTranscription").EnumerateObject());
        Assert.Empty(setup.GetProperty("sessionResumption").EnumerateObject());
        Assert.False(setup.TryGetProperty("proactivity", out _));
        Assert.False(setup.TryGetProperty("enableAffectiveDialog", out _));
        if (level is null)
        {
            Assert.False(config.TryGetProperty("thinkingConfig", out _));
        }
        else
        {
            Assert.Equal(level, config.GetProperty("thinkingConfig").GetProperty("thinkingLevel").GetString());
        }

        Assert.Equal("""{"realtimeInput":{"video":{"mimeType":"image/jpeg","data":"/9gB/9k="}}}""", transport.Sent[1]);
        Assert.Equal("""{"realtimeInput":{"text":"What should I review here?"}}""", transport.Sent[2]);
        Assert.Equal("""{"realtimeInput":{"audio":{"mimeType":"audio/pcm;rate=16000","data":"AQIDBA=="}}}""", transport.Sent[3]);
    }

    [Fact]
    public async Task UnsafeEndpointAndInvalidThinkingLevelNeverReachTransport()
    {
        var transport = new FakeTransport();
        await using var client = new GeminiLiveBidiAdapter(() => transport).CreateSessionClient();
        var request = CreateRequest(ExtendedModel, "MINIMAL");
        await Assert.ThrowsAnyAsync<Exception>(() => client.ConnectAsync(request, Token));
        var tampered = request with { Provider = request.Provider with { Endpoint = request.Provider.Endpoint + "?key=override" } };
        await Assert.ThrowsAnyAsync<Exception>(() => client.ConnectAsync(tampered, Token));
        Assert.False(transport.Connected);
    }

    [Fact]
    public async Task FragmentedRepliesPreserveReasoningStatusAndSurfaceTranscriptAudioAndInterruption()
    {
        var transport = new FakeTransport();
        transport.Enqueue("""{"setupComplete":{}}""");
        transport.Enqueue("""{"serverContent":{"interactionStatus":"IN_PROGRESS","outputTranscription":{"text":"Review "},"turnComplete":true}}""", 25);
        transport.Enqueue("""{"serverContent":{"generationComplete":true}}""");
        transport.Enqueue("""{"serverContent":{"turnComplete":true}}""");
        transport.Enqueue("""{"serverContent":{"interactionStatus":"IDLE"}}""");
        transport.Enqueue("""{"serverContent":{"outputTranscription":{"text":"the selection."},"modelTurn":{"parts":[{"inlineData":{"mimeType":"audio/pcm;rate=24000","data":"AQI="}},{"inlineData":{"mimeType":"audio/pcm","data":"AwQ="}},{"inlineData":{"mimeType":"audio/pcm","data":"AQ=="}}]}}}""");
        transport.Enqueue("""{"serverContent":{"interrupted":true,"modelTurn":{"parts":[{"inlineData":{"mimeType":"audio/pcm","data":"AQI="}}]}}}""");
        await using var client = new GeminiLiveBidiAdapter(() => transport).CreateSessionClient();
        await client.ConnectAsync(CreateRequest(ExtendedModel), Token);
        await using var events = client.ReceiveEventsAsync(Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelInteractionStatusEvent(ModelInteractionStatus.InProgress), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelTextDeltaEvent("Review "), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.IsType<ModelTurnCompletedEvent>(events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelInteractionStatusEvent(ModelInteractionStatus.InProgress), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.IsType<ModelTurnCompletedEvent>(events.Current);
        Assert.Equal(ModelInteractionStatus.InProgress, client.InteractionStatus);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(ModelInteractionStatus.Idle, client.InteractionStatus);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelInteractionStatusEvent(ModelInteractionStatus.Speaking), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelTextDeltaEvent("the selection."), events.Current);
        Assert.True(await events.MoveNextAsync());
        var audio = Assert.IsType<ModelAudioChunkEvent>(events.Current);
        Assert.Equal(24000, audio.SampleRateHz);
        Assert.Equal(new byte[] { 1, 2 }, audio.PcmBytes.ToArray());
        Assert.True(await events.MoveNextAsync());
        var unqualifiedAudio = Assert.IsType<ModelAudioChunkEvent>(events.Current);
        Assert.Equal(24000, unqualifiedAudio.SampleRateHz);
        Assert.Equal(new byte[] { 3, 4 }, unqualifiedAudio.PcmBytes.ToArray());
        Assert.True(await events.MoveNextAsync());
        Assert.Equal(new ModelInteractionStatusEvent(ModelInteractionStatus.Listening), events.Current);
        Assert.True(await events.MoveNextAsync());
        Assert.IsType<ModelTurnInterruptedEvent>(events.Current);
    }

    [Fact]
    public async Task HandshakeAndProviderErrorsRedactCredential()
    {
        const string raw = "wss://provider.example/ws?key=SECRET";
        var transport = new FakeTransport
        {
            Connect = _ => Task.FromException(new WebSocketException(raw))
        };
        await using var client = new GeminiLiveBidiAdapter(() => transport).CreateSessionClient();
        var error = await Assert.ThrowsAnyAsync<Exception>(() => client.ConnectAsync(CreateRequest(StandardModel), Token));
        Assert.DoesNotContain("?key=", error.ToString());
        Assert.DoesNotContain("SECRET", error.ToString());
        Assert.Null(error.InnerException);

        var response = new FakeTransport();
        response.Enqueue("""{"setupComplete":{}}""");
        response.Enqueue(JsonSerializer.Serialize(new { error = new { message = raw } }));
        await using var other = new GeminiLiveBidiAdapter(() => response).CreateSessionClient();
        await other.ConnectAsync(CreateRequest(StandardModel), Token);
        await using var events = other.ReceiveEventsAsync(Token).GetAsyncEnumerator(Token);
        Assert.True(await events.MoveNextAsync());
        var fault = Assert.IsType<ModelSessionFaultEvent>(events.Current);
        Assert.DoesNotContain("SECRET", fault.Message);
        Assert.DoesNotContain("?key=", fault.Message);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EitherStartupBarrierFailureRollsBothSidesBack(bool captureFails)
    {
        var guard = new CaptureScopeGuard();
        var coordinator = CreateConnectingSession(guard);
        var barrierEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fail = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new FakeTransport { Connect = token => captureFails ? Task.CompletedTask : fail.Task.WaitAsync(token) };
        transport.Enqueue("""{"setupComplete":{}}""");
        await using var capture = new TestCapture(async token =>
        {
            barrierEntered.SetResult();
            if (captureFails)
            {
                await fail.Task.WaitAsync(token);
            }
        });
        var live = LiveModelSession.Create(new GeminiLiveBidiAdapter(() => transport), "Local testing");
        var activation = coordinator.TryActivateCaptureAsync(capture, live, CreateRequest(StandardModel), Token);
        await barrierEntered.Task.WaitAsync(Token);
        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.NotNull(guard.CurrentLock);
        Assert.False(coordinator.ActiveTimeIsRunning);
        Assert.Equal(!captureFails, capture.IsCapturing);
        if (captureFails)
        {
            Assert.Single(transport.Sent);
        }

        fail.SetException(new InvalidOperationException("Simulated barrier failure"));
        Assert.False(await activation);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.Equal(captureFails ? SessionFailureCode.SourceUnavailable : SessionFailureCode.ConnectionFailed, coordinator.Failure);
        Assert.False(coordinator.ActiveTimeIsRunning);
        Assert.Null(guard.CurrentLock);
        Assert.True(capture.Stopped);
        Assert.False(capture.IsCapturing);
        Assert.True(transport.Closed);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task SuccessfulDualBarrierForwardsOnlyAfterActivationAndClearsOnStop()
    {
        var guard = new CaptureScopeGuard();
        var coordinator = CreateConnectingSession(guard);
        var transport = new FakeTransport();
        transport.Enqueue("""{"setupComplete":{}}""");
        await using var capture = new TestCapture(_ => Task.CompletedTask);
        var live = LiveModelSession.Create(new GeminiLiveBidiAdapter(() => transport), "Local testing");
        try
        {
            var frame = new CapturedFrame(new byte[] { 1 }, "image/jpeg", 100, 100, DateTimeOffset.UtcNow);
            capture.Publish(frame);
            Assert.True(await coordinator.TryActivateCaptureAsync(capture, live, CreateRequest(StandardModel), Token));
            Assert.Equal(SessionState.Active, coordinator.State);
            Assert.Single(transport.Sent);
            Assert.Null(live.StreamingProviderName);
            var streaming = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            live.StreamingStarted += (_, _) => streaming.TrySetResult();
            live.StartForwarding(capture);
            capture.Publish(frame);
            await streaming.Task.WaitAsync(TimeSpan.FromSeconds(5), Token);
            Assert.Equal("Capture active · Streaming to Local testing",
                CaptureViewLogic.ResolveStatus(false, capture.IsCapturing, live.StreamingProviderName).Label);
            Assert.Equal(2, transport.Sent.Count);
        }
        finally
        {
            await live.StopAsync();
            coordinator.BeginStopping(DateTimeOffset.UtcNow);
            coordinator.CompleteStopping();
        }

        Assert.Null(live.StreamingProviderName);
        Assert.Equal(string.Empty, live.GetReplySnapshot().Text);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task CancellationWhileWaitingForSetupStopsCaptureAndClearsWindowLock()
    {
        using var startup = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var guard = new CaptureScopeGuard();
        var coordinator = CreateConnectingSession(guard);
        var transport = new FakeTransport();
        await using var capture = new TestCapture(_ => Task.CompletedTask);
        var live = LiveModelSession.Create(new GeminiLiveBidiAdapter(() => transport), "Local testing");

        var activation = coordinator.TryActivateCaptureAsync(capture, live, CreateRequest(StandardModel), startup.Token);
        Assert.True(capture.IsCapturing);
        Assert.Equal(SessionState.Connecting, coordinator.State);
        Assert.Single(transport.Sent);
        await startup.CancelAsync();

        Assert.False(await activation);
        Assert.Null(guard.CurrentLock);
        Assert.Equal(SessionState.Idle, coordinator.State);
        Assert.True(capture.Stopped);
        Assert.True(transport.Closed);
        Assert.True(transport.Disposed);
    }

    private static MockSessionCoordinator CreateConnectingSession(CaptureScopeGuard guard)
    {
        var coordinator = new MockSessionCoordinator(captureScopeGuard: guard);
        coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, DateTimeOffset.UtcNow);
        coordinator.ChooseSource(CaptureSource.Window, false, new OpenWindowCandidate(10, "Test", "Test", false, 20));
        coordinator.ConfirmDisclosure();
        return coordinator;
    }

    private static ModelProtocolAdapterRegistry CreateRegistry()
    {
        var registry = new ModelProtocolAdapterRegistry();
        registry.Register(new GeminiLiveBidiAdapter());
        return registry;
    }

    private static ModelSessionStartRequest CreateRequest(string modelId, string? level = null)
    {
        var result = new ProviderManifestValidator(CreateRegistry()).ParseAndValidate(File.ReadAllText(FixturePath));
        Assert.True(result.IsValid, string.Join(Environment.NewLine, result.Errors));
        var provider = Assert.IsType<ProviderCatalogEntry>(result.ToCatalogEntry());
        return new(provider, Assert.Single(provider.Models, model => model.Id == modelId), "SECRET", null, false,
            level is null ? new Dictionary<string, string>() : new Dictionary<string, string> { ["thinkingLevel"] = level });
    }

    private sealed class TestCapture(Func<CancellationToken, Task> start) : IScreenCaptureService
    {
        public bool IsSupported => true;
        public bool IsCapturing { get; private set; }
        public bool Stopped { get; private set; }
        public long CapturedFrameCount => 0;
        public CapturedFrameMetadata? LastFrameMetadata => null;
        public event EventHandler<CapturedFrame>? FrameCaptured;
        public event EventHandler? TargetClosed { add { } remove { } }

        public async Task StartAsync(CaptureStartOptions options, CancellationToken cancellationToken = default)
        {
            await start(cancellationToken);
            IsCapturing = true;
        }

        public Task StopAsync(CancellationToken cancellationToken = default)
        {
            Stopped = true;
            IsCapturing = false;
            return Task.CompletedTask;
        }

        public void Publish(CapturedFrame frame) => FrameCaptured?.Invoke(this, frame);
        public ValueTask DisposeAsync() => new(StopAsync());
    }

    private sealed class FakeTransport : IGeminiLiveTransport
    {
        private readonly Queue<(byte[] Data, bool End)> _responses = new();
        public List<string> Sent { get; } = [];
        public Func<CancellationToken, Task> Connect { get; init; } = _ => Task.CompletedTask;
        public bool Connected { get; private set; }
        public bool Closed { get; private set; }
        public bool Disposed { get; private set; }

        public async Task ConnectAsync(string credential, CancellationToken cancellationToken)
        {
            await Connect(cancellationToken);
            Connected = true;
        }

        public void Enqueue(string json, int splitAt = 0)
        {
            var bytes = Encoding.UTF8.GetBytes(json);
            if (splitAt > 0)
            {
                _responses.Enqueue((bytes[..splitAt], false));
            }

            _responses.Enqueue((bytes[splitAt..], true));
        }

        public ValueTask SendAsync(ReadOnlyMemory<byte> message, CancellationToken cancellationToken)
        {
            Sent.Add(Encoding.UTF8.GetString(message.Span));
            return ValueTask.CompletedTask;
        }

        public async ValueTask<ValueWebSocketReceiveResult> ReceiveAsync(Memory<byte> buffer, CancellationToken cancellationToken)
        {
            if (!_responses.TryDequeue(out var response))
            {
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }

            response.Data!.CopyTo(buffer);
            return new(response.Data.Length, WebSocketMessageType.Text, response.End);
        }

        public Task CloseAsync(CancellationToken cancellationToken)
        {
            Closed = true;
            return Task.CompletedTask;
        }

        public void Dispose() => Disposed = true;
    }
}
