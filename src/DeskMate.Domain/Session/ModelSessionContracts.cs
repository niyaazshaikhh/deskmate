namespace DeskMate.Domain.Session;

/// <summary>Asynchronous turn/reasoning activity state reported by a live or turn-based model session.</summary>
public enum ModelInteractionStatus
{
    Idle,
    Listening,
    InProgress,
    Speaking
}

/// <summary>Validated session initialization payload passed from the application layer to an adapter client.</summary>
public sealed record ModelSessionStartRequest(
    ProviderCatalogEntry Provider,
    ModelCatalogEntry Model,
    string? CredentialSecret,
    ExtendedThinkingLevel? ThinkingLevel,
    bool MicrophoneEnabled,
    IReadOnlyDictionary<string, string> ModelOptions);

/// <summary>Provider-neutral event emitted by an <c>IModelSessionClient</c> stream.</summary>
public abstract record ModelSessionEvent;

public sealed record ModelTextDeltaEvent(string Text, bool IsThoughtSummary = false) : ModelSessionEvent;

public sealed record ModelAudioChunkEvent(ReadOnlyMemory<byte> PcmBytes, int SampleRateHz, int Channels = 1) : ModelSessionEvent;

public sealed record ModelInteractionStatusEvent(ModelInteractionStatus Status) : ModelSessionEvent;

public sealed record ModelTurnCompletedEvent() : ModelSessionEvent;

public sealed record ModelSessionResumptionEvent(string ResumptionHandle) : ModelSessionEvent;

public sealed record ModelSessionFaultEvent(SessionFailureCode Code, string Message, bool IsRecoverable) : ModelSessionEvent;
