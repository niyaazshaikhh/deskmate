using DeskMate.Domain;
using DeskMate.Domain.Session;

namespace DeskMate.Application.Providers;

/// <summary>
/// Unified session transport contract supporting both live bidirectional WebSocket streams
/// and standard request/response turn-based providers.
/// </summary>
public interface IModelSessionClient : IAsyncDisposable
{
    ModelInteractionStatus InteractionStatus { get; }

    Task ConnectAsync(ModelSessionStartRequest request, CancellationToken cancellationToken = default);

    Task SendTextAsync(
        string text,
        bool interruptActiveGeneration = false,
        CancellationToken cancellationToken = default);

    Task SendScreenFrameAsync(
        ReadOnlyMemory<byte> encodedImage,
        string mimeType,
        CancellationToken cancellationToken = default);

    Task SendAudioChunkAsync(
        ReadOnlyMemory<byte> pcmBytes,
        string mimeType,
        CancellationToken cancellationToken = default);

    IAsyncEnumerable<ModelSessionEvent> ReceiveEventsAsync(CancellationToken cancellationToken = default);

    Task DisconnectAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// Pluggable protocol adapter boundary isolating vendor wire formatting, headers, and framing
/// from DeskMate's UI, session coordinator, and domain layers.
/// </summary>
public interface IModelProtocolAdapter
{
    bool IsLive => false;
    string AdapterId { get; }
    bool SupportsLiveAudio { get; }
    bool SupportsScreenFrames { get; }
    bool SupportsExtendedThinking { get; }

    bool CanHandle(ProviderCatalogEntry provider, ModelCatalogEntry model);

    IModelSessionClient CreateSessionClient();
}

/// <summary>Registry resolving reviewed protocol adapters by manifest <c>protocolAdapter</c> ID.</summary>
public interface IModelProtocolAdapterRegistry
{
    IReadOnlyCollection<string> RegisteredAdapterIds { get; }

    void Register(IModelProtocolAdapter adapter);

    bool Unregister(string adapterId);

    bool TryResolve(string? adapterId, out IModelProtocolAdapter? adapter);

    bool TryResolve(ProviderCatalogEntry provider, ModelCatalogEntry model, out IModelProtocolAdapter? adapter);
}

/// <summary>Thread-safe case-insensitive protocol adapter registry.</summary>
public sealed class ModelProtocolAdapterRegistry : IModelProtocolAdapterRegistry
{
    private readonly object _sync = new();
    private readonly Dictionary<string, IModelProtocolAdapter> _adapters = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyCollection<string> RegisteredAdapterIds
    {
        get
        {
            lock (_sync)
            {
                return _adapters.Keys.ToArray();
            }
        }
    }

    public void Register(IModelProtocolAdapter adapter)
    {
        ArgumentNullException.ThrowIfNull(adapter);
        if (string.IsNullOrWhiteSpace(adapter.AdapterId))
        {
            throw new ArgumentException("Protocol adapter ID must be non-empty.", nameof(adapter));
        }

        var key = adapter.AdapterId.Trim();
        lock (_sync)
        {
            if (_adapters.ContainsKey(key))
            {
                throw new InvalidOperationException(
                    $"Protocol adapter '{key}' is already registered. Adapter IDs must be unique.");
            }

            _adapters[key] = adapter;
        }
    }

    public bool Unregister(string adapterId)
    {
        if (string.IsNullOrWhiteSpace(adapterId))
        {
            return false;
        }

        lock (_sync)
        {
            return _adapters.Remove(adapterId.Trim());
        }
    }

    public bool TryResolve(string? adapterId, out IModelProtocolAdapter? adapter)
    {
        if (string.IsNullOrWhiteSpace(adapterId))
        {
            adapter = null;
            return false;
        }

        lock (_sync)
        {
            return _adapters.TryGetValue(adapterId.Trim(), out adapter);
        }
    }

    public bool TryResolve(ProviderCatalogEntry provider, ModelCatalogEntry model, out IModelProtocolAdapter? adapter)
    {
        ArgumentNullException.ThrowIfNull(provider);
        ArgumentNullException.ThrowIfNull(model);

        if (TryResolve(provider.ProtocolAdapter, out var candidate) &&
            candidate is not null &&
            candidate.CanHandle(provider, model))
        {
            adapter = candidate;
            return true;
        }

        adapter = null;
        return false;
    }
}
