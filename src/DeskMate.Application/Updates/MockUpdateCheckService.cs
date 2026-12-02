using DeskMate.Domain.Updates;

namespace DeskMate.Application.Updates;

/// <summary>
/// Deterministic in-memory mock implementation of <see cref="IUpdateCheckService"/> with zero network calls.
/// </summary>
public sealed class MockUpdateCheckService : IUpdateCheckService
{
    public static readonly TimeSpan DefaultSimulatedDelay = TimeSpan.FromMilliseconds(220);

    public static AppUpdateInfo DefaultMockAvailableUpdate { get; } = new(
        Version: "0.2.0",
        PublishedAtUtc: new DateTimeOffset(2026, 12, 1, 12, 0, 0, TimeSpan.Zero),
        ReleaseNotesUrl: "https://example.com/deskmate/releases/0.2.0",
        DownloadUrl: "https://example.com/deskmate/releases/v0.2.0/DeskMate-0.2.0-x64.exe",
        Sha256: "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855");

    private readonly object _sync = new();
    private readonly TimeSpan _simulatedDelay;
    private AppUpdateStatus _mockOutcome;
    private AppUpdateInfo _availableUpdate;

    public MockUpdateCheckService(
        TimeSpan? simulatedDelay = null,
        AppUpdateStatus defaultOutcome = AppUpdateStatus.UpToDate,
        AppUpdateInfo? availableUpdate = null)
    {
        ValidateOutcome(defaultOutcome);
        _simulatedDelay = simulatedDelay is { } delay && delay > TimeSpan.Zero
            ? delay
            : (simulatedDelay == TimeSpan.Zero ? TimeSpan.Zero : DefaultSimulatedDelay);
        _mockOutcome = defaultOutcome;
        _availableUpdate = availableUpdate ?? DefaultMockAvailableUpdate;
    }

    public AppUpdateStatus MockOutcome
    {
        get
        {
            lock (_sync)
            {
                return _mockOutcome;
            }
        }
        set
        {
            ValidateOutcome(value);
            lock (_sync)
            {
                _mockOutcome = value;
            }
        }
    }

    public void ConfigureAvailableUpdate(AppUpdateInfo info)
    {
        ArgumentNullException.ThrowIfNull(info);
        lock (_sync)
        {
            _availableUpdate = info;
        }
    }

    public async Task<AppUpdateCheckResult> CheckForUpdatesAsync(
        string currentVersion,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();

        AppUpdateStatus outcome;
        AppUpdateInfo updateInfo;
        lock (_sync)
        {
            outcome = _mockOutcome;
            updateInfo = _availableUpdate;
        }

        if (_simulatedDelay > TimeSpan.Zero)
        {
            await Task.Delay(_simulatedDelay, cancellationToken).ConfigureAwait(false);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var normalizedVersion = string.IsNullOrWhiteSpace(currentVersion) ? "v0.1.0" : currentVersion.Trim();

        return outcome switch
        {
            AppUpdateStatus.UpToDate => new AppUpdateCheckResult(
                AppUpdateStatus.UpToDate,
                normalizedVersion),
            AppUpdateStatus.UpdateAvailable => new AppUpdateCheckResult(
                AppUpdateStatus.UpdateAvailable,
                normalizedVersion,
                updateInfo),
            AppUpdateStatus.OfflineOrError => new AppUpdateCheckResult(
                AppUpdateStatus.OfflineOrError,
                normalizedVersion,
                ErrorMessage: "Couldn't check for updates. Check your internet connection and try again."),
            _ => throw new InvalidOperationException($"Unsupported update outcome: {outcome}.")
        };
    }

    private static void ValidateOutcome(AppUpdateStatus status)
    {
        if (status is not (AppUpdateStatus.UpToDate or AppUpdateStatus.UpdateAvailable or AppUpdateStatus.OfflineOrError))
        {
            throw new ArgumentOutOfRangeException(
                nameof(status),
                status,
                "Configured mock outcome must be UpToDate, UpdateAvailable, or OfflineOrError.");
        }
    }
}
