using DeskMate.Domain;

namespace DeskMate.Application.History;

public sealed class InMemoryHistoryRepository : IHistoryRepository
{
    private readonly object _sync = new();
    private readonly Dictionary<string, HistoryRecord> _records = new(StringComparer.Ordinal);
    private bool _disposed;

    public string? LastWarning => null;

    public IReadOnlyList<HistoryRecord> LoadRecent(DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            PruneExpiredLocked(cutoff);
            return HistoryRetention.OrderNewestFirst(_records.Values).ToArray();
        }
    }

    public bool TrySaveSession(HistoryRecord record, DateTimeOffset nowUtc, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(record);
        HistoryRetention.ValidateTimestamps(record);
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            _records[record.Id] = record with { Events = Array.AsReadOnly(record.Events.ToArray()) };
            PruneExpiredLocked(cutoff);
        }

        errorMessage = null;
        return true;
    }

    public int PruneExpired(DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return PruneExpiredLocked(cutoff);
        }
    }

    private int PruneExpiredLocked(DateTimeOffset cutoff)
    {
        var expiredIds = _records.Values.Where(record => record.EndedAtUtc < cutoff).Select(record => record.Id).ToArray();
        foreach (var id in expiredIds)
        {
            _records.Remove(id);
        }

        return expiredIds.Length;
    }

    public void Dispose()
    {
        lock (_sync)
        {
            _disposed = true;
            _records.Clear();
        }
    }
}
