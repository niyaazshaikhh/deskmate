using System.Text;

namespace DeskMate.Domain.Session;

/// <summary>Asynchronous turn/reasoning activity state reported by a live or turn-based model session.</summary>
public enum ModelInteractionStatus
{
    /// <summary>Session is idle and awaiting user input.</summary>
    Idle,

    /// <summary>Session is listening for voice or multimodal input.</summary>
    Listening,

    /// <summary>Model is generating or processing extended reasoning.</summary>
    InProgress,

    /// <summary>Model is streaming spoken audio or textual output.</summary>
    Speaking
}

/// <summary>Validated session initialization payload passed from the application layer to an adapter client.</summary>
/// <param name="Provider">Resolved provider catalog entry.</param>
/// <param name="Model">Resolved model catalog entry.</param>
/// <param name="CredentialSecret">Credential fetched from the OS vault or null when unauthenticated.</param>
/// <param name="ThinkingLevel">Active extended thinking level override.</param>
/// <param name="MicrophoneEnabled">Whether microphone capture is initially enabled.</param>
/// <param name="ModelOptions">Validated non-secret per-model options.</param>
public sealed record ModelSessionStartRequest(
    ProviderCatalogEntry Provider,
    ModelCatalogEntry Model,
    string? CredentialSecret,
    ExtendedThinkingLevel? ThinkingLevel,
    bool MicrophoneEnabled,
    IReadOnlyDictionary<string, string> ModelOptions)
{
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("CredentialSecret = ").Append(string.IsNullOrWhiteSpace(CredentialSecret) ? "<empty>" : "[REDACTED]");
        builder.Append(", ThinkingLevel = ").Append(ThinkingLevel);
        builder.Append(", MicrophoneEnabled = ").Append(MicrophoneEnabled);
        return true;
    }
}

/// <summary>Provider-neutral event emitted by an <c>IModelSessionClient</c> stream.</summary>
public abstract record ModelSessionEvent;

/// <summary>Incremental text or thought summary delta produced by the model.</summary>
/// <param name="Text">Text chunk emitted during generation.</param>
/// <param name="IsThoughtSummary">True when the chunk represents an internal reasoning summary.</param>
public sealed record ModelTextDeltaEvent(string Text, bool IsThoughtSummary = false) : ModelSessionEvent;

/// <summary>PCM audio chunk synthesized by a live audio-capable model.</summary>
/// <param name="PcmBytes">Signed 16-bit PCM sample buffer.</param>
/// <param name="SampleRateHz">Audio sample rate in hertz.</param>
/// <param name="Channels">Audio channel count (mono defaults to <c>1</c>).</param>
public sealed record ModelAudioChunkEvent(ReadOnlyMemory<byte> PcmBytes, int SampleRateHz, int Channels = 1) : ModelSessionEvent;

/// <summary>Updated interaction activity state emitted by the session client.</summary>
/// <param name="Status">New activity state.</param>
public sealed record ModelInteractionStatusEvent(ModelInteractionStatus Status) : ModelSessionEvent;

/// <summary>Signals that the current model turn completed.</summary>
public sealed record ModelTurnCompletedEvent() : ModelSessionEvent;

/// <summary>Signals that the active model turn was interrupted (barge-in or cancellation).</summary>
public sealed record ModelTurnInterruptedEvent() : ModelSessionEvent;

/// <summary>Session resumption handle provided by a live streaming backend.</summary>
/// <param name="ResumptionHandle">Opaque short-lived resumption token.</param>
public sealed record ModelSessionResumptionEvent(string ResumptionHandle) : ModelSessionEvent;

/// <summary>Safe fault notification emitted when the provider connection encounters an error.</summary>
/// <param name="Code">Categorical failure reason.</param>
/// <param name="Message">Sanitized user-facing fault message.</param>
/// <param name="IsRecoverable">True when the session can offer retry or recovery.</param>
public sealed record ModelSessionFaultEvent(SessionFailureCode Code, string Message, bool IsRecoverable) : ModelSessionEvent;
