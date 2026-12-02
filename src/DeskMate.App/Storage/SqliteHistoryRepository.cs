using System.Security.Cryptography;
using System.Text;
using DeskMate.Application.History;
using DeskMate.Application.Storage;
using DeskMate.Domain;
using Microsoft.Data.Sqlite;

namespace DeskMate.App.Storage;

public sealed class SqliteHistoryRepository : IHistoryRepository
{
    private const int SchemaVersion = 1;
    private const int SqliteCorrupt = 11;
    private const int SqliteNotADatabase = 26;
    private const string UnavailableMessage = "DeskMate could not access local session history.";
    private const string RecoveryMessage = "DeskMate set aside a damaged history database and started a new history.";
    private const string CreateSchema = """
        CREATE TABLE sessions (
            id                       TEXT    NOT NULL PRIMARY KEY,
            started_at_utc_ticks     INTEGER NOT NULL,
            ended_at_utc_ticks       INTEGER NOT NULL,
            time_zone_id             TEXT    NOT NULL,
            active_duration_ticks    INTEGER NOT NULL,
            model_id                 TEXT    NOT NULL,
            capture_kind             INTEGER NOT NULL
        ) STRICT;
        CREATE INDEX sessions_by_end ON sessions (ended_at_utc_ticks);
        CREATE INDEX sessions_by_start ON sessions (started_at_utc_ticks DESC, id);
        CREATE TABLE session_events (
            session_id              TEXT    NOT NULL REFERENCES sessions(id) ON DELETE CASCADE,
            position                INTEGER NOT NULL,
            occurred_at_utc_ticks   INTEGER NOT NULL,
            kind                    INTEGER NOT NULL,
            PRIMARY KEY (session_id, position)
        ) STRICT;
        PRAGMA user_version = 1;
        """;

    private readonly object _sync = new();
    private readonly string _filePath;
    private readonly string _directory;
    private readonly string _connectionString;
    private readonly string _mutexName;
    private bool _disposed;

    public SqliteHistoryRepository(string filePath)
    {
        _filePath = Path.GetFullPath(filePath);
        _directory = Path.GetDirectoryName(_filePath) ?? throw new ArgumentException("A database file path is required.", nameof(filePath));
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = _filePath,
            DefaultTimeout = 3,
            Pooling = false
        }.ToString();
        // Serialize quarantine and recreation with operations from other DeskMate instances.
        var mutexPath = OperatingSystem.IsWindows() ? _filePath.ToUpperInvariant() : _filePath;
        _mutexName = "DeskMate.History." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(mutexPath)));
    }

    public string? LastWarning { get; private set; }

    public IReadOnlyList<HistoryRecord> LoadRecent(DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        return Execute<IReadOnlyList<HistoryRecord>>(connection =>
        {
            DeleteExpired(connection, cutoff);
            using var query = CreateCommand(connection, """
                SELECT s.id, s.started_at_utc_ticks, s.ended_at_utc_ticks, s.time_zone_id,
                       s.active_duration_ticks, s.model_id, s.capture_kind, e.occurred_at_utc_ticks, e.kind
                FROM sessions AS s
                LEFT JOIN session_events AS e ON e.session_id = s.id
                ORDER BY s.started_at_utc_ticks DESC, s.id, e.position;
                """);
            using var rows = query.ExecuteReader();
            var records = new List<HistoryRecord>();
            List<HistoryLifecycleEvent>? events = null;
            string? lastId = null;
            while (rows.Read())
            {
                var id = rows.GetString(0);
                if (!StringComparer.Ordinal.Equals(id, lastId))
                {
                    events = [];
                    lastId = id;
                    records.Add(new HistoryRecord(
                        id, ReadUtc(rows, 1), ReadUtc(rows, 2), rows.GetString(3),
                        TimeSpan.FromTicks(rows.GetInt64(4)), rows.GetString(5),
                        (HistoryCaptureKind)rows.GetInt32(6), events.AsReadOnly()));
                }

                if (!rows.IsDBNull(7))
                {
                    events!.Add(new HistoryLifecycleEvent(ReadUtc(rows, 7), (HistoryLifecycleKind)rows.GetInt32(8)));
                }
            }

            return records.AsReadOnly();
        });
    }

    public bool TrySaveSession(HistoryRecord record, DateTimeOffset nowUtc, out string? errorMessage)
    {
        ArgumentNullException.ThrowIfNull(record);
        HistoryRetention.ValidateTimestamps(record);
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        try
        {
            Execute(connection =>
            {
                using var transaction = connection.BeginTransaction();
                SaveSession(connection, transaction, record);
                DeleteExpired(connection, cutoff, transaction);
                transaction.Commit();
                return true;
            });
            errorMessage = null;
            return true;
        }
        catch (HistoryStorageException error)
        {
            errorMessage = error.Message;
            return false;
        }
    }

    public int PruneExpired(DateTimeOffset nowUtc)
    {
        var cutoff = HistoryRetention.GetCutoffUtc(nowUtc);
        return Execute(connection => DeleteExpired(connection, cutoff));
    }

    private static void SaveSession(SqliteConnection connection, SqliteTransaction transaction, HistoryRecord record)
    {
        using var upsert = CreateCommand(connection, """
            INSERT INTO sessions (id, started_at_utc_ticks, ended_at_utc_ticks, time_zone_id,
                                  active_duration_ticks, model_id, capture_kind)
            VALUES ($id, $start, $end, $zone, $duration, $model, $capture)
            ON CONFLICT(id) DO UPDATE SET started_at_utc_ticks = excluded.started_at_utc_ticks,
                ended_at_utc_ticks = excluded.ended_at_utc_ticks, time_zone_id = excluded.time_zone_id,
                active_duration_ticks = excluded.active_duration_ticks, model_id = excluded.model_id,
                capture_kind = excluded.capture_kind;
            """, transaction);
        upsert.Parameters.AddWithValue("$id", record.Id);
        upsert.Parameters.AddWithValue("$start", record.StartedAtUtc.Ticks);
        upsert.Parameters.AddWithValue("$end", record.EndedAtUtc.Ticks);
        upsert.Parameters.AddWithValue("$zone", record.TimeZoneId);
        upsert.Parameters.AddWithValue("$duration", record.CumulativeActiveDuration.Ticks);
        upsert.Parameters.AddWithValue("$model", record.ModelId);
        upsert.Parameters.AddWithValue("$capture", (int)record.CaptureKind);
        upsert.ExecuteNonQuery();

        using var deleteEvents = CreateCommand(connection, "DELETE FROM session_events WHERE session_id = $id;", transaction);
        deleteEvents.Parameters.AddWithValue("$id", record.Id);
        deleteEvents.ExecuteNonQuery();

        using var insertEvent = CreateCommand(connection, """
            INSERT INTO session_events (session_id, position, occurred_at_utc_ticks, kind)
            VALUES ($id, $position, $occurred, $kind);
            """, transaction);
        insertEvent.Parameters.AddWithValue("$id", record.Id);
        var position = insertEvent.Parameters.Add("$position", SqliteType.Integer);
        var occurred = insertEvent.Parameters.Add("$occurred", SqliteType.Integer);
        var kind = insertEvent.Parameters.Add("$kind", SqliteType.Integer);
        for (var index = 0; index < record.Events.Count; index++)
        {
            var item = record.Events[index];
            position.Value = index;
            occurred.Value = item.OccurredAtUtc.Ticks;
            kind.Value = (int)item.Kind;
            insertEvent.ExecuteNonQuery();
        }
    }

    private static int DeleteExpired(SqliteConnection connection, DateTimeOffset cutoff, SqliteTransaction? transaction = null)
    {
        using var delete = CreateCommand(connection, "DELETE FROM sessions WHERE ended_at_utc_ticks < $cutoff;", transaction);
        delete.Parameters.AddWithValue("$cutoff", cutoff.Ticks);
        return delete.ExecuteNonQuery();
    }

    private T Execute<T>(Func<SqliteConnection, T> operation)
    {
        lock (_sync)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            LastWarning = null;
            try
            {
                using var pathMutex = new Mutex(false, _mutexName);
                AcquirePathMutex(pathMutex);
                try
                {
                    try
                    {
                        return WithConnection(operation);
                    }
                    catch (SqliteException error) when (error.SqliteErrorCode is SqliteCorrupt or SqliteNotADatabase)
                    {
                        QuarantineDatabase();
                        var result = WithConnection(operation);
                        LastWarning = RecoveryMessage;
                        return result;
                    }
                }
                finally
                {
                    pathMutex.ReleaseMutex();
                }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or SqliteException
                                               or ArgumentOutOfRangeException or InvalidCastException or FormatException or OverflowException)
            {
                throw new HistoryStorageException(UnavailableMessage);
            }
        }
    }

    private static void AcquirePathMutex(Mutex pathMutex)
    {
        try
        {
            if (!pathMutex.WaitOne(TimeSpan.FromSeconds(3)))
            {
                throw new HistoryStorageException(UnavailableMessage);
            }
        }
        catch (AbandonedMutexException)
        {
            // The caller holds the mutex after an abandoned wait. SQLite recovers its journal on open.
        }
    }

    private T WithConnection<T>(Func<SqliteConnection, T> operation)
    {
        EnsureSafePaths();
        Directory.CreateDirectory(_directory);
        EnsureSafePaths();
        using var connection = new SqliteConnection(_connectionString);
        connection.Open();
        ExecuteSql(connection, "PRAGMA busy_timeout = 3000; PRAGMA foreign_keys = ON; PRAGMA secure_delete = ON; PRAGMA trusted_schema = OFF;");
        EnsureSchema(connection);
        using var journal = CreateCommand(connection, "PRAGMA journal_mode = WAL;");
        if (!StringComparer.OrdinalIgnoreCase.Equals(journal.ExecuteScalar() as string, "wal"))
        {
            throw new HistoryStorageException(UnavailableMessage);
        }

        return operation(connection);
    }

    private static void EnsureSchema(SqliteConnection connection)
    {
        using var versionQuery = CreateCommand(connection, "PRAGMA user_version;");
        var version = (long)versionQuery.ExecuteScalar()!;
        switch (version)
        {
            case SchemaVersion:
                return;
            case 0:
                using (var transaction = connection.BeginTransaction())
                {
                    using var objects = CreateCommand(connection, "SELECT count(*) FROM sqlite_schema;", transaction);
                    if ((long)objects.ExecuteScalar()! != 0)
                    {
                        throw new HistoryStorageException(UnavailableMessage);
                    }

                    ExecuteSql(connection, CreateSchema, transaction);
                    transaction.Commit();
                }

                return;
            default:
                throw new HistoryStorageException("This version of DeskMate cannot open the local history database.");
        }
    }

    private void EnsureSafePaths()
    {
        LocalStoragePaths.EnsureRegularDirectories(_directory);
        foreach (var suffix in new[] { "", "-wal", "-shm", "-journal" })
        {
            LocalStoragePaths.EnsureRegularFileIfPresent(_filePath + suffix);
        }
    }

    private void QuarantineDatabase()
    {
        EnsureSafePaths();
        var backup = $"{_filePath}.{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}.{Guid.NewGuid():N}.corrupt";
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
        {
            var path = _filePath + suffix;
            if (File.Exists(path))
            {
                File.Move(path, backup + suffix);
            }
        }

        File.Move(_filePath, backup);
    }

    private static DateTimeOffset ReadUtc(SqliteDataReader row, int ordinal) => new(row.GetInt64(ordinal), TimeSpan.Zero);

    private static SqliteCommand CreateCommand(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        return command;
    }

    private static void ExecuteSql(SqliteConnection connection, string sql, SqliteTransaction? transaction = null)
    {
        using var command = CreateCommand(connection, sql, transaction);
        command.ExecuteNonQuery();
    }

    public void Dispose()
    {
        lock (_sync)
        {
            // Pooling is disabled so completed operations already released their native connections.
            _disposed = true;
        }
    }
}
