namespace DeskMate.Domain.Updates;

/// <summary>Lifecycle state for a manual user-initiated application update check.</summary>
public enum AppUpdateStatus
{
    Idle,
    Checking,
    UpToDate,
    UpdateAvailable,
    OfflineOrError
}

/// <summary>Immutable metadata describing an available update binary and checksum.</summary>
public sealed record AppUpdateInfo(
    string Version,
    DateTimeOffset PublishedAtUtc,
    string ReleaseNotesUrl,
    string DownloadUrl,
    string Sha256);

/// <summary>Result produced by an <see cref="AppUpdateStatus"/> update check.</summary>
public sealed record AppUpdateCheckResult(
    AppUpdateStatus Status,
    string CurrentVersion,
    AppUpdateInfo? AvailableUpdate = null,
    string? ErrorMessage = null);
