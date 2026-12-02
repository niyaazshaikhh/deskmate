using DeskMate.Domain;

namespace DeskMate.Application.History;

public interface IHistoryRepository : IDisposable
{
    /// <summary>A warning that the last operation recreated the database after damage, if any.</summary>
    string? LastWarning { get; }

    /// <summary>Prunes expired records and returns current records in descending start-time order.</summary>
    IReadOnlyList<HistoryRecord> LoadRecent(DateTimeOffset nowUtc);
    bool TrySaveSession(HistoryRecord record, DateTimeOffset nowUtc, out string? errorMessage);
    int PruneExpired(DateTimeOffset nowUtc);
}

/// <summary>Reports a History storage failure with a user-safe message.</summary>
public sealed class HistoryStorageException(string message) : Exception(message);
