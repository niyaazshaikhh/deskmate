using System.Diagnostics.CodeAnalysis;

namespace DeskMate.Domain.Updates;

/// <summary>Lifecycle state for a manual user-initiated application update check.</summary>
public enum AppUpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    OfflineOrError,
    Unconfigured
}

/// <summary>Immutable metadata describing an available update binary and checksum.</summary>
public sealed record AppUpdateInfo(
    string Version,
    DateTimeOffset PublishedAtUtc,
    string ReleaseNotesUrl,
    string DownloadUrl,
    Sha256Digest Sha256);

/// <summary>Evidence that the received bytes match a trusted digest and the approved HTTPS origin.</summary>
public sealed class VerifiedArtifactMetadata
{
    private VerifiedArtifactMetadata(Uri source, Sha256Digest digest, int size)
    {
        Source = source;
        Digest = digest;
        Size = size;
    }

    public Uri Source { get; }
    public Sha256Digest Digest { get; }
    public int Size { get; }

    public static bool TryVerify(
        Uri trustedOrigin,
        Uri requestedUri,
        Uri responseUri,
        Sha256Digest expectedDigest,
        ReadOnlySpan<byte> payload,
        [NotNullWhen(true)] out VerifiedArtifactMetadata? verified)
    {
        verified = null;
        if (!ProviderEndpointPolicy.HasOrigin(trustedOrigin) || trustedOrigin.Scheme != Uri.UriSchemeHttps ||
            !ProviderEndpointPolicy.IsPublicHost(trustedOrigin) ||
            !ProviderEndpointPolicy.IsSameOrigin(trustedOrigin, requestedUri) ||
            !ProviderEndpointPolicy.IsSameOrigin(trustedOrigin, responseUri) ||
            !expectedDigest.Matches(payload))
        {
            return false;
        }

        verified = new VerifiedArtifactMetadata(responseUri, expectedDigest, payload.Length);
        return true;
    }
}

/// <summary>Result produced by an <see cref="AppUpdateStatus"/> update check.</summary>
public sealed record AppUpdateCheckResult(
    AppUpdateStatus Status,
    string CurrentVersion,
    AppUpdateInfo? AvailableUpdate = null,
    string? ErrorMessage = null,
    bool IsPreview = false);
