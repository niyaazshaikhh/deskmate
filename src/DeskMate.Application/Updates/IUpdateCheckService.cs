using System.Diagnostics.CodeAnalysis;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Updates;

/// <summary>
/// Application port for manual, user-initiated application update checks.
/// Discovery returns a checksum expectation. Downloaded bytes require
/// <see cref="VerifiedArtifactMetadata"/> from a reviewed HTTPS origin before use.
/// Windows installer launch requires <see cref="VerifiedWindowsInstaller"/>.
/// </summary>
public interface IUpdateCheckService
{
    Task<AppUpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default);
}

/// <summary>Implemented by the future Windows update adapter using reviewed publisher trust configuration.</summary>
public interface IWindowsInstallerSignatureVerifier
{
    bool HasValidAuthenticodeFromApprovedPublisher(ReadOnlySpan<byte> installer);
}

/// <summary>Evidence of origin, digest, and publisher checks on the same Windows installer bytes.</summary>
public sealed class VerifiedWindowsInstaller
{
    private VerifiedWindowsInstaller(VerifiedArtifactMetadata artifact) => Artifact = artifact;

    public VerifiedArtifactMetadata Artifact { get; }

    public static bool TryVerify(
        Uri trustedOrigin,
        Uri requestedUri,
        Uri responseUri,
        Sha256Digest expectedDigest,
        ReadOnlySpan<byte> installer,
        IWindowsInstallerSignatureVerifier signatureVerifier,
        [NotNullWhen(true)] out VerifiedWindowsInstaller? verified)
    {
        verified = null;
        if (!VerifiedArtifactMetadata.TryVerify(trustedOrigin, requestedUri, responseUri, expectedDigest, installer, out var artifact) ||
            !signatureVerifier.HasValidAuthenticodeFromApprovedPublisher(installer))
        {
            return false;
        }

        verified = new VerifiedWindowsInstaller(artifact);
        return true;
    }
}
