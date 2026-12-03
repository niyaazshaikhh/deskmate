using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using DeskMate.Application.Catalog;
using DeskMate.Application.Network;
using DeskMate.Application.Storage;
using DeskMate.Domain;
using DeskMate.Domain.Updates;

namespace DeskMate.Application.Updates;

public sealed record VerifiedInstallerDownloadResult(
    bool Succeeded,
    string? FilePath = null,
    VerifiedWindowsInstaller? Installer = null,
    string? ErrorMessage = null);

/// <summary>
/// Live <see cref="IUpdateCheckService"/> fetching release metadata over HTTPS via
/// <see cref="VerifiedHttpDownloader"/>, enforcing strict SemVer comparison, pinned origins,
/// required <see cref="Sha256Digest"/> metadata, and <see cref="IAuthenticodeVerifier"/> checks.
/// Fails closed when configured with placeholder (<c>example.com</c>) or non-HTTPS URLs.
/// </summary>
public sealed class RemoteUpdateCheckService : IUpdateCheckService
{
    public const int SupportedSchemaVersion = 1;
    public const long MaxInstallerBytes = 128L * 1024 * 1024;
    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    private readonly VerifiedHttpDownloader _downloader;
    private readonly Uri? _updateManifestUrl;
    private readonly Uri? _manifestOrigin;
    private readonly Uri? _trustedDownloadOrigin;
    private readonly IAuthenticodeVerifier _authenticodeVerifier;
    private readonly object _sync = new();
    private readonly IReadOnlyCollection<string> _allowedPublisherThumbprints;
    private readonly string _architecture;
    private string? _cachedETag;
    private AppUpdateCheckResult? _cachedResult;

    public RemoteUpdateCheckService(
        VerifiedHttpDownloader downloader,
        Uri? updateManifestUrl = null,
        IAuthenticodeVerifier? authenticodeVerifier = null,
        IReadOnlyCollection<string>? allowedPublisherThumbprints = null,
        Uri? trustedDownloadOrigin = null,
        string? architecture = null)
    {
        _downloader = downloader ?? throw new ArgumentNullException(nameof(downloader));
        _authenticodeVerifier = authenticodeVerifier ?? UnsupportedAuthenticodeVerifier.Instance;
        _allowedPublisherThumbprints = allowedPublisherThumbprints?.ToArray() ?? [];
        _architecture = string.IsNullOrWhiteSpace(architecture)
            ? (RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64")
            : architecture.Trim().ToLowerInvariant();

        if (VerifiedHttpDownloader.IsTrustedHttpsUrl(updateManifestUrl))
        {
            _updateManifestUrl = updateManifestUrl;
            _manifestOrigin = new Uri(updateManifestUrl!.GetLeftPart(UriPartial.Authority), UriKind.Absolute);
            _trustedDownloadOrigin = VerifiedHttpDownloader.IsTrustedHttpsUrl(trustedDownloadOrigin)
                ? new Uri(trustedDownloadOrigin!.GetLeftPart(UriPartial.Authority), UriKind.Absolute)
                : _manifestOrigin;
        }
    }

    public bool IsConfigured => _updateManifestUrl is not null && _manifestOrigin is not null;

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var displayCurrentVersion = string.IsNullOrWhiteSpace(currentVersion) ? "v0.1.0" : currentVersion.Trim();
        var normalizedCurrent = NormalizeSemVer(displayCurrentVersion);

        if (!IsConfigured)
        {
            return new AppUpdateCheckResult(
                AppUpdateStatus.Unconfigured,
                displayCurrentVersion,
                ErrorMessage: "Live updates are not configured yet (placeholder endpoint).",
                IsPreview: true);
        }

        if (!ProviderManifestValidator.TryParseSemVer(normalizedCurrent, out var currentSemVer))
        {
            return new AppUpdateCheckResult(
                AppUpdateStatus.OfflineOrError,
                displayCurrentVersion,
                ErrorMessage: "Installed application version could not be parsed.",
                IsPreview: false);
        }

        string? currentIfNoneMatch;
        lock (_sync)
        {
            currentIfNoneMatch = _cachedETag;
        }

        var download = await _downloader.DownloadJsonAsync(
            _updateManifestUrl!,
            _manifestOrigin!,
            VerifiedHttpDownloader.MaxRegistryOrUpdateJsonBytes,
            cancellationToken,
            currentIfNoneMatch).ConfigureAwait(false);

        if (download.Succeeded && download.NotModified)
        {
            lock (_sync)
            {
                if (_cachedResult is { } cached)
                {
                    _cachedETag = download.ETag ?? _cachedETag;
                    return cached with { CurrentVersion = displayCurrentVersion };
                }
            }
        }

        if (!download.Succeeded || download.Bytes is null)
        {
            return new AppUpdateCheckResult(
                AppUpdateStatus.OfflineOrError,
                displayCurrentVersion,
                ErrorMessage: download.ErrorMessage ?? "Couldn't check for updates. Check your internet connection and try again.",
                IsPreview: false);
        }

        if (!TryParseUpdateManifest(download.Bytes, out var remoteSemVer, out var info, out var parseError) ||
            info is null || remoteSemVer is null)
        {
            return new AppUpdateCheckResult(
                AppUpdateStatus.OfflineOrError,
                displayCurrentVersion,
                ErrorMessage: parseError ?? "Update metadata failed security validation.",
                IsPreview: false);
        }

        var result = remoteSemVer > currentSemVer
            ? new AppUpdateCheckResult(
                AppUpdateStatus.UpdateAvailable,
                displayCurrentVersion,
                info,
                IsPreview: false)
            : new AppUpdateCheckResult(
                AppUpdateStatus.UpToDate,
                displayCurrentVersion,
                IsPreview: false);

        lock (_sync)
        {
            _cachedETag = download.ETag;
            _cachedResult = result;
        }

        return result;
    }

    /// <summary>
    /// Downloads the installer over pinned HTTPS, verifies <see cref="Sha256Digest"/> and
    /// Windows Authenticode publisher signature before exposing a staged file path.
    /// Deletes any unverified file immediately.
    /// </summary>
    public async Task<VerifiedInstallerDownloadResult> DownloadAndVerifyInstallerAsync(
        AppUpdateInfo update,
        string? stagingRootDirectory = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(update);
        cancellationToken.ThrowIfCancellationRequested();

        if (!IsConfigured || _trustedDownloadOrigin is null)
        {
            return new VerifiedInstallerDownloadResult(
                Succeeded: false,
                ErrorMessage: "Live update downloads are not configured.");
        }

        if (_allowedPublisherThumbprints.Count == 0)
        {
            return new VerifiedInstallerDownloadResult(
                Succeeded: false,
                ErrorMessage: "No approved installer publisher thumbprints are configured.");
        }

        if (!Uri.TryCreate(update.DownloadUrl, UriKind.Absolute, out var downloadUri) ||
            !VerifiedHttpDownloader.IsTrustedHttpsUrl(downloadUri, _trustedDownloadOrigin))
        {
            return new VerifiedInstallerDownloadResult(
                Succeeded: false,
                ErrorMessage: "Installer download URL must match the pinned HTTPS release origin.");
        }

        var download = await _downloader.DownloadVerifiedBytesAsync(
            downloadUri,
            _trustedDownloadOrigin,
            update.Sha256,
            MaxInstallerBytes,
            cancellationToken).ConfigureAwait(false);

        if (!download.Succeeded || download.Bytes is null || download.Artifact is null)
        {
            return new VerifiedInstallerDownloadResult(
                Succeeded: false,
                ErrorMessage: download.ErrorMessage ?? "Installer verification failed.");
        }

        var rootDir = string.IsNullOrWhiteSpace(stagingRootDirectory)
            ? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "DeskMate",
                "updates")
            : Path.GetFullPath(stagingRootDirectory);

        string? stagedPath = null;
        try
        {
            LocalStoragePaths.EnsureRegularDirectories(rootDir);
            Directory.CreateDirectory(rootDir);
            LocalStoragePaths.EnsureRegularDirectories(rootDir);

            stagedPath = Path.Combine(rootDir, $"DeskMate-Update-{Guid.NewGuid():N}.exe");
            LocalStoragePaths.EnsureRegularFileIfPresent(stagedPath);
            await File.WriteAllBytesAsync(stagedPath, download.Bytes, cancellationToken).ConfigureAwait(false);

            if (!VerifiedWindowsInstaller.TryVerifyFile(
                    _trustedDownloadOrigin,
                    downloadUri,
                    download.Artifact.Source,
                    update.Sha256,
                    download.Bytes,
                    stagedPath,
                    _authenticodeVerifier,
                    _allowedPublisherThumbprints,
                    out var verifiedInstaller,
                    out var verifyError))
            {
                TryDeleteFile(stagedPath);
                return new VerifiedInstallerDownloadResult(
                    Succeeded: false,
                    ErrorMessage: verifyError ?? "Installer failed Authenticode signature verification.");
            }

            return new VerifiedInstallerDownloadResult(
                Succeeded: true,
                stagedPath,
                verifiedInstaller);
        }
        catch (OperationCanceledException)
        {
            if (stagedPath is not null)
            {
                TryDeleteFile(stagedPath);
            }

            throw;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (stagedPath is not null)
            {
                TryDeleteFile(stagedPath);
            }

            return new VerifiedInstallerDownloadResult(
                Succeeded: false,
                ErrorMessage: "Could not stage installer file safely.");
        }
    }

    private bool TryParseUpdateManifest(
        ReadOnlySpan<byte> rawBytes,
        out Version? remoteVersion,
        out AppUpdateInfo? updateInfo,
        out string? errorMessage)
    {
        remoteVersion = null;
        updateInfo = null;
        errorMessage = null;

        if (rawBytes.IsEmpty || rawBytes.Length > VerifiedHttpDownloader.MaxRegistryOrUpdateJsonBytes)
        {
            errorMessage = "Update manifest payload is empty or exceeds size limits.";
            return false;
        }

        if (rawBytes.StartsWith(Encoding.UTF8.Preamble))
        {
            rawBytes = rawBytes[Encoding.UTF8.Preamble.Length..];
        }

        string json;
        try
        {
            json = StrictUtf8.GetString(rawBytes);
        }
        catch (DecoderFallbackException)
        {
            errorMessage = "Update manifest contains invalid UTF-8.";
            return false;
        }

        JsonDocument doc;
        try
        {
            doc = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
        }
        catch (JsonException)
        {
            errorMessage = "Update manifest JSON could not be parsed.";
            return false;
        }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                errorMessage = "Update manifest root must be a JSON object.";
                return false;
            }

            if (!root.TryGetProperty("schemaVersion", out var schemaProp) ||
                schemaProp.ValueKind != JsonValueKind.Number ||
                !schemaProp.TryGetInt32(out var schemaVersion) ||
                schemaVersion != SupportedSchemaVersion)
            {
                errorMessage = $"Update manifest schemaVersion must be {SupportedSchemaVersion}.";
                return false;
            }

            var versionRaw = ReadRequiredText(root, "version");
            var normalizedRemote = NormalizeSemVer(versionRaw);
            if (!ProviderManifestValidator.TryParseSemVer(normalizedRemote, out var parsedVersion))
            {
                errorMessage = "Update manifest 'version' must use numeric MAJOR.MINOR.PATCH format.";
                return false;
            }

            var publishedRaw = ReadRequiredText(root, "publishedAtUtc");
            if (publishedRaw is null ||
                !DateTimeOffset.TryParse(
                    publishedRaw,
                    CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                    out var publishedAtUtc))
            {
                errorMessage = "Update manifest 'publishedAtUtc' is invalid.";
                return false;
            }

            var notesRaw = ReadRequiredText(root, "releaseNotesUrl");
            if (!Uri.TryCreate(notesRaw, UriKind.Absolute, out var notesUri) ||
                !VerifiedHttpDownloader.IsTrustedHttpsUrl(notesUri))
            {
                errorMessage = "Update manifest 'releaseNotesUrl' must use a public HTTPS URL.";
                return false;
            }

            if (!root.TryGetProperty("assets", out var assetsProp) ||
                assetsProp.ValueKind != JsonValueKind.Object ||
                !assetsProp.TryGetProperty(_architecture, out var archAsset) ||
                archAsset.ValueKind != JsonValueKind.Object)
            {
                errorMessage = $"Update manifest does not contain an asset for '{_architecture}'.";
                return false;
            }

            var downloadUrlRaw = ReadRequiredText(archAsset, "url");
            if (!Uri.TryCreate(downloadUrlRaw, UriKind.Absolute, out var downloadUri) ||
                !VerifiedHttpDownloader.IsTrustedHttpsUrl(downloadUri, _trustedDownloadOrigin))
            {
                errorMessage = "Update asset 'url' must use HTTPS matching the pinned release origin.";
                return false;
            }

            var shaRaw = ReadRequiredText(archAsset, "sha256");
            if (string.IsNullOrWhiteSpace(shaRaw) || shaRaw.Length != 64 || !shaRaw.All(Uri.IsHexDigit))
            {
                errorMessage = "Update asset 'sha256' must contain exactly 64 hexadecimal characters.";
                return false;
            }

            remoteVersion = parsedVersion;
            updateInfo = new AppUpdateInfo(
                normalizedRemote,
                publishedAtUtc,
                notesUri.ToString(),
                downloadUri.ToString(),
                new Sha256Digest(shaRaw));
            return true;
        }
    }

    private static string NormalizeSemVer(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return string.Empty;
        }

        var trimmed = raw.Trim();
        return trimmed.StartsWith('v') || trimmed.StartsWith('V')
            ? trimmed[1..]
            : trimmed;
    }

    private static string? ReadRequiredText(JsonElement obj, string propertyName) =>
        obj.TryGetProperty(propertyName, out var prop) &&
        prop.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(prop.GetString())
            ? prop.GetString()!.Trim()
            : null;

    private static void TryDeleteFile(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Best-effort cleanup of failed update staging files.
        }
    }
}
