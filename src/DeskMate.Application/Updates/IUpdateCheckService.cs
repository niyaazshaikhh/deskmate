using DeskMate.Domain.Updates;

namespace DeskMate.Application.Updates;

/// <summary>
/// Application port for manual, user-initiated application update checks.
/// </summary>
public interface IUpdateCheckService
{
    Task<AppUpdateCheckResult> CheckForUpdatesAsync(string currentVersion, CancellationToken cancellationToken = default);
}
