using DeskMate.Application.Network;

namespace DeskMate.App;

/// <summary>
/// Centralized compile-time production trust-pinning configuration seam for DeskMate's live
/// verified registry index, release update manifest, ECDSA P-256 adapter-pack signing keys, and
/// Windows Authenticode publisher certificate thumbprints.
/// <para>
/// Placeholder (<c>https://example.com/</c>) endpoints and empty key/thumbprint sets intentionally
/// fail closed across both Release and live verification paths until Milestone 8B live cutover.
/// </para>
/// </summary>
public static class ReleaseTrustConfiguration
{
    /// <summary>
    /// Pre-release placeholder for the pinned HTTPS remote model pack registry index URL.
    /// Replace with the verified production registry URL in Milestone 8B.
    /// </summary>
    public const string RegistryIndexUrl = "https://example.com/deskmate/providers/registry.json";

    /// <summary>
    /// Pre-release placeholder for the pinned HTTPS release update manifest (<c>update.json</c>) URL.
    /// Replace with the verified production update manifest URL in Milestone 8B.
    /// </summary>
    public const string UpdateManifestUrl = "https://example.com/deskmate/updates/latest.json";

    /// <summary>
    /// Pre-release placeholder for the pinned HTTPS download origin hosting verified Windows release
    /// installers referenced by <c>update.json</c>. Replace alongside <see cref="UpdateManifestUrl"/>
    /// in Milestone 8B when installer binaries live on a separate HTTPS origin (for example GitHub Releases).
    /// </summary>
    public const string ReleaseDownloadOriginUrl = "https://example.com/deskmate/updates";

    /// <summary>Absolute URI parsed from <see cref="RegistryIndexUrl"/>.</summary>
    public static Uri RegistryIndexUri { get; } = new(RegistryIndexUrl, UriKind.Absolute);

    /// <summary>Absolute URI parsed from <see cref="UpdateManifestUrl"/>.</summary>
    public static Uri UpdateManifestUri { get; } = new(UpdateManifestUrl, UriKind.Absolute);

    /// <summary>Absolute URI parsed from <see cref="ReleaseDownloadOriginUrl"/>.</summary>
    public static Uri ReleaseDownloadOriginUri { get; } = new(ReleaseDownloadOriginUrl, UriKind.Absolute);

    /// <summary>
    /// Pinned ECDSA P-256 SubjectPublicKeyInfo (SPKI) PEM public keys trusted to verify signed
    /// remote adapter packs. Empty by default so remote executable pack installation fails closed
    /// until Milestone 8B key provisioning.
    /// </summary>
    public static IReadOnlyList<string> PinnedAdapterSigningPublicKeysPem { get; } = [];

    /// <summary>
    /// Pinned Authenticode signing certificate thumbprints trusted for downloaded Windows
    /// installers. Empty by default so live installer verification fails closed until Milestone 8B
    /// signing provisioning.
    /// </summary>
    public static IReadOnlyList<string> PinnedInstallerPublisherThumbprints { get; } = [];

    /// <summary>
    /// Returns <c>true</c> only when the live registry URL is non-placeholder HTTPS and at least
    /// one pinned ECDSA P-256 signing key is configured.
    /// </summary>
    public static bool IsLiveRegistryConfigured =>
        VerifiedHttpDownloader.IsTrustedHttpsUrl(RegistryIndexUri) &&
        PinnedAdapterSigningPublicKeysPem.Count > 0;

    /// <summary>
    /// Returns <c>true</c> only when the live update manifest URL is non-placeholder HTTPS, the
    /// download origin is non-placeholder HTTPS, and at least one Authenticode thumbprint is pinned.
    /// </summary>
    public static bool IsLiveUpdatesConfigured =>
        VerifiedHttpDownloader.IsTrustedHttpsUrl(UpdateManifestUri) &&
        VerifiedHttpDownloader.IsTrustedHttpsUrl(ReleaseDownloadOriginUri) &&
        PinnedInstallerPublisherThumbprints.Count > 0;

    /// <summary>
    /// Returns <c>true</c> only when both live registry and live update trust pins are configured.
    /// </summary>
    public static bool IsLiveTrustConfigured => IsLiveRegistryConfigured && IsLiveUpdatesConfigured;
}
