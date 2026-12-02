using System.Runtime.CompilerServices;
using System.Threading.Channels;
using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Providers;

/// <summary>
/// Purely in-memory Phase 3 mock protocol adapter with zero network or socket calls.
/// Validates the full plug-and-play adapter pipeline before Phase 4/5 transports are wired.
/// </summary>
public sealed class MockProtocolAdapter : IModelProtocolAdapter
{
    public const string DefaultAdapterId = "mock-guided";

    public string AdapterId { get; }
    public bool SupportsLiveAudio { get; }
    public bool SupportsScreenFrames { get; }
    public bool SupportsExtendedThinking { get; }

    public MockProtocolAdapter(
        string adapterId = DefaultAdapterId,
        bool supportsLiveAudio = true,
        bool supportsScreenFrames = true,
        bool supportsExtendedThinking = true)
    {
        if (string.IsNullOrWhiteSpace(adapterId))
        {
            throw new ArgumentException("Adapter ID cannot be blank.", nameof(adapterId));
        }

        AdapterId = adapterId.Trim();
        SupportsLiveAudio = supportsLiveAudio;
        SupportsScreenFrames = supportsScreenFrames;
        SupportsExtendedThinking = supportsExtendedThinking;
    }

    public bool CanHandle(ProviderCatalogEntry provider, ModelCatalogEntry model)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);
        return StringComparer.OrdinalIgnoreCase.Equals(provider.ProtocolAdapter?.Trim(), AdapterId);
    }

    public IModelSessionClient CreateSessionClient() => new MockModelSessionClient();
}

/// <summary>Deterministic in-memory <see cref="IModelSessionClient"/> streaming lifecycle and text events.</summary>
public sealed class MockModelSessionClient : IModelSessionClient
{
    private readonly Channel<ModelSessionEvent> _events = Channel.CreateUnbounded<ModelSessionEvent>();
    private readonly object _sync = new();
    private ModelSessionStartRequest? _activeRequest;
    private bool _connected;
    private bool _disposed;

    public ModelInteractionStatus InteractionStatus { get; private set; } = ModelInteractionStatus.Idle;
    public int ReceivedFrameCount { get; private set; }
    public int ReceivedAudioChunkCount { get; private set; }

    public Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _activeRequest = request;
            _connected = true;
            InteractionStatus = ModelInteractionStatus.Idle;
        }

        _events.Writer.TryWrite(new ModelInteractionStatusEvent(ModelInteractionStatus.Idle));
        return Task.CompletedTask;
    }

    public Task SendTextAsync(
        string text,
        bool interruptActiveGeneration = false,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new ArgumentException("Prompt text must not be empty.", nameof(text));
        }

        cancellationToken.ThrowIfCancellationRequested();

        ModelSessionStartRequest request;
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_connected || _activeRequest is null)
            {
                throw new InvalidOperationException("ConnectAsync must succeed before sending input.");
            }

            request = _activeRequest;
            InteractionStatus = ModelInteractionStatus.InProgress;
        }

        _events.Writer.TryWrite(new ModelInteractionStatusEvent(ModelInteractionStatus.InProgress));

        if (request.ThinkingLevel is { } thinkingLevel)
        {
            _events.Writer.TryWrite(new ModelTextDeltaEvent(
                $"Mock thinking ({thinkingLevel}) summary for {request.Model.DisplayName}.",
                IsThoughtSummary: true));
        }

        var interruptedPrefix = interruptActiveGeneration ? "[Interrupted] " : string.Empty;
        _events.Writer.TryWrite(new ModelTextDeltaEvent(
            $"{interruptedPrefix}[Mock {request.Model.DisplayName}] Offline guidance ready for prompt ({text.Trim().Length} chars)."));
        _events.Writer.TryWrite(new ModelTurnCompletedEvent());

        lock (_sync)
        {
            InteractionStatus = ModelInteractionStatus.Idle;
        }

        _events.Writer.TryWrite(new ModelInteractionStatusEvent(ModelInteractionStatus.Idle));
        return Task.CompletedTask;
    }

    public Task SendScreenFrameAsync(
        ReadOnlyMemory<byte> encodedImage,
        string mimeType,
        CancellationToken cancellationToken = default)
    {
        if (encodedImage.IsEmpty)
        {
            throw new ArgumentException("Encoded image payload must not be empty.", nameof(encodedImage));
        }

        if (string.IsNullOrWhiteSpace(mimeType))
        {
            throw new ArgumentException("Image MIME type is required.", nameof(mimeType));
        }

        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_connected)
            {
                throw new InvalidOperationException("ConnectAsync must succeed before sending frames.");
            }

            ReceivedFrameCount++;
        }

        return Task.CompletedTask;
    }

    public Task SendAudioChunkAsync(
        ReadOnlyMemory<byte> pcmBytes,
        int sampleRateHz,
        CancellationToken cancellationToken = default)
    {
        if (pcmBytes.IsEmpty)
        {
            throw new ArgumentException("PCM audio payload must not be empty.", nameof(pcmBytes));
        }

        if (sampleRateHz <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(sampleRateHz), "Sample rate must be positive.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (!_connected)
            {
                throw new InvalidOperationException("ConnectAsync must succeed before sending audio.");
            }

            ReceivedAudioChunkCount++;
        }

        return Task.CompletedTask;
    }

    public async IAsyncEnumerable<ModelSessionEvent> ReceiveEventsAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        while (await _events.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
        {
            while (_events.Reader.TryRead(out var item))
            {
                yield return item;
            }
        }
    }

    public Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        lock (_sync)
        {
            _connected = false;
            InteractionStatus = ModelInteractionStatus.Idle;
        }

        _events.Writer.TryComplete();
        return Task.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        lock (_sync)
        {
            if (_disposed)
            {
                return ValueTask.CompletedTask;
            }

            _disposed = true;
            _connected = false;
            InteractionStatus = ModelInteractionStatus.Idle;
        }

        _events.Writer.TryComplete();
        return ValueTask.CompletedTask;
    }
}
