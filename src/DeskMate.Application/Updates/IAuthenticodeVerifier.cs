namespace DeskMate.Application.Updates;

/// <summary>OS-agnostic port verifying file Authenticode signatures against pinned publisher thumbprints.</summary>
public interface IAuthenticodeVerifier
{
    bool VerifySignedFile(
        string filePath,
        IReadOnlyCollection<string> allowedPublisherThumbprints,
        out string? errorMessage);
}

/// <summary>Fail-closed Authenticode verifier for non-Windows hosts or unconfigured test environments.</summary>
public sealed class UnsupportedAuthenticodeVerifier : IAuthenticodeVerifier
{
    public static UnsupportedAuthenticodeVerifier Instance { get; } = new();

    private UnsupportedAuthenticodeVerifier()
    {
    }

    public bool VerifySignedFile(
        string filePath,
        IReadOnlyCollection<string> allowedPublisherThumbprints,
        out string? errorMessage)
    {
        errorMessage = "Windows Authenticode publisher verification is unavailable on this host.";
        return false;
    }
}
