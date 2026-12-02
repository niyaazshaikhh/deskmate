namespace DeskMate.Domain.Session;

/// <summary>Provider-neutral lifecycle states shared by mock and future session workflows.</summary>
public enum SessionState
{
    Idle,
    Preflight,
    SelectingSource,
    Disclosure,
    Connecting,
    Active,
    Interrupted,
    ReselectingSource,
    Stopping
}

/// <summary>Safe, content-free causes suitable for UI state and operational diagnostics.</summary>
public enum SessionFailureCode
{
    ModelRequired,
    CredentialRequired,
    SourceUnavailable,
    PermissionDenied,
    ConnectionFailed,
    ProviderDisconnected,
    CaptureSourceLost,
    RecoveryCancelled
}

public readonly record struct SessionStateTransition(SessionState From, SessionState To);

/// <summary>Single source of truth for legal session lifecycle transitions.</summary>
public static class SessionTransitionRules
{
    private static readonly IReadOnlySet<SessionStateTransition> LegalTransitions = new HashSet<SessionStateTransition>
    {
        new(SessionState.Idle, SessionState.Preflight),
        new(SessionState.Preflight, SessionState.SelectingSource),
        new(SessionState.Preflight, SessionState.Disclosure),
        new(SessionState.Preflight, SessionState.Connecting),
        new(SessionState.Preflight, SessionState.Idle),
        new(SessionState.Preflight, SessionState.Stopping),
        new(SessionState.SelectingSource, SessionState.Disclosure),
        new(SessionState.SelectingSource, SessionState.Connecting),
        new(SessionState.SelectingSource, SessionState.Idle),
        new(SessionState.SelectingSource, SessionState.Stopping),
        new(SessionState.Disclosure, SessionState.Connecting),
        new(SessionState.Disclosure, SessionState.Idle),
        new(SessionState.Disclosure, SessionState.Interrupted),
        new(SessionState.Disclosure, SessionState.Stopping),
        new(SessionState.Connecting, SessionState.Active),
        new(SessionState.Connecting, SessionState.Idle),
        new(SessionState.Connecting, SessionState.Interrupted),
        new(SessionState.Connecting, SessionState.Stopping),
        new(SessionState.Active, SessionState.Interrupted),
        new(SessionState.Active, SessionState.Stopping),
        new(SessionState.Interrupted, SessionState.Connecting),
        new(SessionState.Interrupted, SessionState.ReselectingSource),
        new(SessionState.Interrupted, SessionState.Stopping),
        new(SessionState.ReselectingSource, SessionState.Disclosure),
        new(SessionState.ReselectingSource, SessionState.Connecting),
        new(SessionState.ReselectingSource, SessionState.Interrupted),
        new(SessionState.ReselectingSource, SessionState.Stopping),
        new(SessionState.Stopping, SessionState.Idle)
    };

    public static IReadOnlySet<SessionStateTransition> AllLegalTransitions => LegalTransitions;

    public static bool CanTransition(SessionState from, SessionState to) =>
        LegalTransitions.Contains(new SessionStateTransition(from, to));

    public static void EnsureTransition(SessionState from, SessionState to)
    {
        if (!CanTransition(from, to))
        {
            throw new InvalidOperationException($"Illegal session state transition: {from} → {to}.");
        }
    }
}
