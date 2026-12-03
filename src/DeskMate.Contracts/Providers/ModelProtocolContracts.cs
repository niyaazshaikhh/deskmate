using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Providers;

/// <summary>
/// Unified session transport contract supporting both live bidirectional WebSocket streams
/// and standard request/response turn-based providers.
/// </summary>
public interface IModelSessionClient : IAsyncDisposable
{
    /// <summary>Current interaction state reported by the transport client.</summary>
    ModelInteractionStatus InteractionStatus { get; }

    /// <summary>Opens and authenticates the model session for <paramref name="request"/>.</summary>
    Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken = default);

    /// <summary>Sends a user text prompt over the active session.</summary>
    Task SendTextAsync(
        string text,
        bool interruptActiveGeneration = false,
        CancellationToken cancellationToken = default);

    /// <summary>Sends an encoded screen or window frame to the active session.</summary>
    Task SendScreenFrameAsync(
        ReadOnlyMemory<byte> encodedImage,
        string mimeType,
        CancellationToken cancellationToken = default);

    /// <summary>Sends a microphone PCM audio chunk to the active session.</summary>
    Task SendAudioChunkAsync(
        ReadOnlyMemory<byte> pcmBytes,
        string mimeType,
        CancellationToken cancellationToken = default);

    /// <summary>Streams normalized events emitted by the model backend.</summary>
    IAsyncEnumerable<ModelSessionEvent> ReceiveEventsAsync(CancellationToken cancellationToken = default);

    /// <summary>Gracefully disconnects the session transport.</summary>
    Task DisconnectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Pluggable protocol adapter boundary isolating vendor wire formatting, headers, and framing
/// from DeskMate's UI, session coordinator, and domain layers.
/// </summary>
public interface IModelProtocolAdapter
{
    /// <summary>Indicates whether the adapter uses a persistent live streaming session.</summary>
    bool IsLive => false;

    /// <summary>Unique adapter identifier referenced by manifest <c>protocolAdapter</c>.</summary>
    string AdapterId { get; }

    /// <summary>Indicates whether this adapter supports bidirectional live audio streaming.</summary>
    bool SupportsLiveAudio { get; }

    /// <summary>Indicates whether this adapter accepts screen capture frames.</summary>
    bool SupportsScreenFrames { get; }

    /// <summary>Indicates whether this adapter exposes extended thinking budgets.</summary>
    bool SupportsExtendedThinking { get; }

    /// <summary>Determines whether this adapter can service <paramref name="provider"/> and <paramref name="model"/>.</summary>
    bool CanHandle(ProviderCatalogEntry provider, ModelCatalogEntry model);

    /// <summary>Instantiates a fresh per-session transport client.</summary>
    IModelSessionClient CreateSessionClient();
}
