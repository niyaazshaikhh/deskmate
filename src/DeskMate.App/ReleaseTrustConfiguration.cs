using DeskMate.Application.Network;

namespace DeskMate.App;

/// <summary>
/// Centralized compile-time production trust-pinning configuration seam for DeskMate's live
/// verified registry index, release update manifest, ECDSA P-256 adapter-pack signing keys, and
/// Windows Authenticode publisher certificate thumbprints.
/// <para>
/// Registry and update endpoints are pinned. Installer verification fails closed until a production
/// Authenticode publisher certificate is provisioned and its thumbprint is pinned.
/// </para>
/// </summary>
public static class ReleaseTrustConfiguration
{
    /// <summary>
    /// Pinned HTTPS remote model pack registry index.
    /// </summary>
    public const string RegistryIndexUrl = "https://deskmate-registry.pages.dev/index.json";

    /// <summary>
    /// Pinned HTTPS URL for the latest GitHub Release update manifest (<c>update.json</c>).
    /// </summary>
    public const string UpdateManifestUrl = "https://github.com/niyaazshaikhh/deskmate/releases/latest/download/update.json";

    /// <summary>
    /// GitHub Releases download base URL for Windows release assets referenced by <c>update.json</c>.
    /// </summary>
    public const string ReleaseDownloadOriginUrl = "https://github.com/niyaazshaikhh/deskmate/releases/download";

    /// <summary>Absolute URI parsed from <see cref="RegistryIndexUrl"/>.</summary>
    public static Uri RegistryIndexUri { get; } = new(RegistryIndexUrl, UriKind.Absolute);

    /// <summary>Absolute URI parsed from <see cref="UpdateManifestUrl"/>.</summary>
    public static Uri UpdateManifestUri { get; } = new(UpdateManifestUrl, UriKind.Absolute);

    /// <summary>Absolute URI parsed from <see cref="ReleaseDownloadOriginUrl"/>.</summary>
    public static Uri ReleaseDownloadOriginUri { get; } = new(ReleaseDownloadOriginUrl, UriKind.Absolute);

    /// <summary>
    /// Primary and backup ECDSA P-256 SPKI public keys trusted to verify signed remote adapter packs.
    /// </summary>
    public static IReadOnlyList<string> PinnedAdapterSigningPublicKeysPem { get; } =
    [
        // Primary production key.
        """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEJHmKt0xn1XaDBSluGK9KCNU4gq9E
        BVomJXuKPvCj84oZyZrhtojxFEiAH3ZtyBan7V9BXug9ptEmEJpQLJi+YQ==
        -----END PUBLIC KEY-----
        """,
        // Backup production key for rotation.
        """
        -----BEGIN PUBLIC KEY-----
        MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAE9ThsimTHqmcsoxlzfMy1+CZ4Q9i8
        lQgGalXsBswrZiHOut/DM0DzQYyQLj6XYO3NmZSLdoChMOTNcDcRJGHhaw==
        -----END PUBLIC KEY-----
        """
    ];

    /// <summary>
    /// Pinned Authenticode signing certificate thumbprints trusted for downloaded Windows
    /// installers. Keep empty until the production code-signing certificate is provisioned.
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
    /// Returns <c>true</c> when the manifest and download origin use non-placeholder HTTPS
    /// and at least one Authenticode publisher thumbprint is pinned.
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
