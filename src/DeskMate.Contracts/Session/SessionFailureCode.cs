namespace DeskMate.Domain.Session;

/// <summary>Safe, content-free causes suitable for UI state and operational diagnostics.</summary>
public enum SessionFailureCode
{
    /// <summary>No model has been selected or installed.</summary>
    ModelRequired,

    /// <summary>The selected provider requires an API credential before starting.</summary>
    CredentialRequired,

    /// <summary>No valid screen or window capture source was available.</summary>
    SourceUnavailable,

    /// <summary>OS capture or device permission was denied.</summary>
    PermissionDenied,

    /// <summary>Initial provider connection could not be established.</summary>
    ConnectionFailed,

    /// <summary>An active provider connection dropped unexpectedly.</summary>
    ProviderDisconnected,

    /// <summary>The locked capture target closed, changed owner, or became unavailable.</summary>
    CaptureSourceLost,

    /// <summary>The user cancelled source reselection or session recovery.</summary>
    RecoveryCancelled
}
