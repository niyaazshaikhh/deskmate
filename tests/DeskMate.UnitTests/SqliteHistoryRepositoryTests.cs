using DeskMate.App.Storage;
using DeskMate.App.Views;
using DeskMate.Application;
using DeskMate.Application.Capture;
using DeskMate.Application.History;
using DeskMate.Application.Session;
using DeskMate.Domain;
using DeskMate.Domain.Session;
using Microsoft.Data.Sqlite;
using Xunit;

namespace DeskMate.UnitTests;

public sealed class SqliteHistoryRepositoryTests : IDisposable
{
    private static readonly DateTimeOffset NowUtc = new(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
    private readonly DirectoryInfo _directory = Directory.CreateTempSubdirectory("DeskMateHistoryTests-");
    private string DatabasePath => Path.Combine(_directory.FullName, "history.db");

    [Theory]
    [InlineData("Asia/Kolkata")]
    [InlineData("Pacific Standard Time")]
    public void RoundTrip_PreservesEveryRecordFieldAndDerivesInterruptedOutcome(string timeZoneId)
    {
        var expected = CreateRecord("saved-session", NowUtc, timeZoneId);
        using (var repository = new SqliteHistoryRepository(DatabasePath))
        {
            Assert.True(repository.TrySaveSession(expected, NowUtc, out var error), error);
        }

        using var restarted = new SqliteHistoryRepository(DatabasePath);
        var actual = Assert.Single(restarted.LoadRecent(NowUtc));
        Assert.Equal(expected, actual with { Events = expected.Events });
        Assert.Equal(expected.Events, actual.Events);
        var outcome = HistoryViewLogic.ResolveSessionStatus(actual);
        Assert.True(outcome.IsInterrupted);
        Assert.False(outcome.HasFailure);
        Assert.Equal("Interrupted", outcome.Label);
    }

    [Fact]
    public void SaveReplacesEventsAtomicallyAndRollsBackWhenTimelineInsertFails()
    {
        using var repository = new SqliteHistoryRepository(DatabasePath);
        var record = CreateRecord("updated-session", NowUtc);
        Assert.True(repository.TrySaveSession(record, NowUtc, out _));
        using var inspection = OpenInspectionConnection();
        using var command = inspection.CreateCommand();
        command.CommandText = """
            CREATE TRIGGER reject_event BEFORE INSERT ON session_events
            BEGIN
                SELECT RAISE(ABORT, 'test insert failure');
            END;
            """;
        command.ExecuteNonQuery();

        var replacement = record with
        {
            ModelId = "example-provider-b/example-b-guided",
            Events = [new HistoryLifecycleEvent(NowUtc, HistoryLifecycleKind.SessionEnded)]
        };
        Assert.False(repository.TrySaveSession(replacement, NowUtc, out var error));
        Assert.NotNull(error);
        Assert.DoesNotContain("test insert failure", error, StringComparison.Ordinal);
        var unchanged = Assert.Single(repository.LoadRecent(NowUtc));
        Assert.Equal(record.ModelId, unchanged.ModelId);
        Assert.Equal(record.Events, unchanged.Events);

        command.CommandText = "DROP TRIGGER reject_event;";
        command.ExecuteNonQuery();
        Assert.True(repository.TrySaveSession(replacement, NowUtc, out error), error);
        var reloaded = Assert.Single(repository.LoadRecent(NowUtc));
        Assert.Equal(replacement.ModelId, reloaded.ModelId);
        Assert.Equal(replacement.Events, reloaded.Events);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Retention_PrunesOnLoadOrSaveAndCascadesOnlyExpiredEvents(bool pruneOnSave)
    {
        using var repository = new SqliteHistoryRepository(DatabasePath);
        var cutoff = HistoryRetention.GetCutoffUtc(NowUtc);
        var expired = CreateRecord("expired", cutoff.AddTicks(-1));
        var boundary = CreateRecord("boundary", cutoff);
        var newest = CreateRecord("newest", NowUtc.AddDays(-1));
        Assert.True(repository.TrySaveSession(expired, cutoff, out _));
        Assert.True(repository.TrySaveSession(boundary, cutoff, out _));
        Assert.True(repository.TrySaveSession(newest, pruneOnSave ? NowUtc : cutoff, out _));
        if (!pruneOnSave)
        {
            Assert.Equal(3, CountRows("SELECT count(*) FROM sessions;"));
            Assert.Equal(new[] { newest.Id, boundary.Id }, repository.LoadRecent(NowUtc).Select(row => row.Id));
        }

        Assert.Equal(2, CountRows("SELECT count(*) FROM sessions;"));
        Assert.Equal(newest.Events.Count + boundary.Events.Count, CountRows("SELECT count(*) FROM session_events;"));
        Assert.Equal(0, CountRows("SELECT count(*) FROM session_events WHERE session_id = 'expired';"));
        Assert.Equal(new[] { newest.Id, boundary.Id }, repository.LoadRecent(NowUtc).Select(row => row.Id));
        Assert.Equal(1, repository.PruneExpired(NowUtc.AddTicks(1)));
        Assert.Equal(newest.Id, Assert.Single(repository.LoadRecent(NowUtc)).Id);
    }

    [Fact]
    public void Schema_ContainsOnlyApprovedRecordAndTimelineColumns()
    {
        using var repository = new SqliteHistoryRepository(DatabasePath);
        Assert.Empty(repository.LoadRecent(NowUtc));
        using var connection = OpenInspectionConnection();
        using var query = connection.CreateCommand();
        query.CommandText = "PRAGMA user_version;";
        Assert.Equal(1L, query.ExecuteScalar());
        query.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", query.ExecuteScalar());

        query.CommandText = "SELECT name FROM sqlite_schema WHERE type = 'table' ORDER BY name;";
        Assert.Equal(new[] { "session_events", "sessions" }, ReadNames(query));
        query.CommandText = "SELECT name FROM pragma_table_info('sessions') ORDER BY cid;";
        Assert.Equal(new[] { "id", "started_at_utc_ticks", "ended_at_utc_ticks", "time_zone_id",
            "active_duration_ticks", "model_id", "capture_kind" }, ReadNames(query));
        query.CommandText = "SELECT name FROM pragma_table_info('session_events') ORDER BY cid;";
        Assert.Equal(new[] { "session_id", "position", "occurred_at_utc_ticks", "kind" }, ReadNames(query));
    }

    [Fact]
    public void CorruptDatabase_IsQuarantinedAndStartupWarningAllowsNewSessions()
    {
        var damaged = new string('x', 1024);
        File.WriteAllText(DatabasePath, damaged);
        using var store = new MockUiStateStore(NullUserPreferencesStore.Instance, catalogService: null,
            historyRepository: new SqliteHistoryRepository(DatabasePath), historyClock: new FixedClock(NowUtc));

        Assert.Empty(store.HistoryRecords);
        Assert.Contains("damaged history database", store.HistoryPersistenceWarning);
        var backup = Assert.Single(_directory.GetFiles("history.db.*.corrupt"));
        Assert.Equal(damaged, File.ReadAllText(backup.FullName));
        Assert.True(store.RecordCompletedSession(CreateRecord("after-recovery", NowUtc), NowUtc));
        Assert.Equal("after-recovery", Assert.Single(store.HistoryRecords).Id);
    }

    [Fact]
    public void NewerDatabaseSchema_IsPreservedWithoutQuarantine()
    {
        using (var connection = OpenInspectionConnection())
        {
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version = 2;";
            command.ExecuteNonQuery();
        }

        using var repository = new SqliteHistoryRepository(DatabasePath);
        Assert.Throws<HistoryStorageException>(() => repository.LoadRecent(NowUtc));
        Assert.False(repository.TrySaveSession(CreateRecord("rejected", NowUtc), NowUtc, out _));
        Assert.Empty(_directory.GetFiles("*.corrupt"));
        Assert.Equal(2, CountRows("PRAGMA user_version;"));
    }

    [Fact]
    public void DatabaseFileReparsePoint_IsRefusedWithoutTouchingItsTarget()
    {
        var targetPath = Path.Combine(_directory.FullName, "outside.db");
        File.WriteAllText(targetPath, "untouched target");
        try
        {
            File.CreateSymbolicLink(DatabasePath, targetPath);
        }
        catch (IOException error) when (OperatingSystem.IsWindows() && (error.HResult & 0xffff) == 1314)
        {
            Assert.Skip("Creating a file symbolic link requires Windows Developer Mode or the symbolic-link privilege.");
        }

        using var repository = new SqliteHistoryRepository(DatabasePath);
        Assert.Throws<HistoryStorageException>(() => repository.LoadRecent(NowUtc));
        Assert.False(repository.TrySaveSession(CreateRecord("rejected", NowUtc), NowUtc, out _));
        Assert.Equal("untouched target", File.ReadAllText(targetPath));
        Assert.True(File.GetAttributes(DatabasePath).HasFlag(FileAttributes.ReparsePoint));
    }

    [Fact]
    public void DatabaseDirectoryReparsePoint_IsRefusedWithoutCreatingFilesAtItsTarget()
    {
        var target = _directory.CreateSubdirectory("outside");
        var link = Path.Combine(_directory.FullName, "redirect");
        try
        {
            if (OperatingSystem.IsWindows())
            {
                UserPreferencesPersistenceTests.CreateWindowsJunction(link, target.FullName);
            }
            else
            {
                Directory.CreateSymbolicLink(link, target.FullName);
            }

            using var repository = new SqliteHistoryRepository(Path.Combine(link, "history.db"));
            Assert.Throws<HistoryStorageException>(() => repository.LoadRecent(NowUtc));
            Assert.False(repository.TrySaveSession(CreateRecord("rejected", NowUtc), NowUtc, out _));
            Assert.Empty(target.GetFileSystemInfos());
        }
        finally
        {
            if (Directory.Exists(link))
            {
                Directory.Delete(link);
            }
        }
    }

    [Fact]
    public void Coordinator_PersistsOnlyActivatedSessionsAndRestartHydratesExactHistory()
    {
        using (var store = NewState())
        {
            var coordinator = new MockSessionCoordinator(store);
            var historyChanged = 0;
            store.HistoryChanged += () => historyChanged++;
            _ = coordinator.BeginPreflight("example-a-guided", false, CaptureSource.Window, false, NowUtc);
            Assert.Empty(store.HistoryRecords);

            coordinator.PreviewActive("example-a-guided", CaptureSource.FullScreen, false, NowUtc);
            coordinator.BeginStopping(NowUtc.AddSeconds(1));
            coordinator.CompleteStopping();
            Assert.Empty(store.HistoryRecords);

            _ = coordinator.BeginPreflight("example-a-guided", true, CaptureSource.Window, false, NowUtc);
            var target = new OpenWindowCandidate(1, "Private window title", "Private process", false, 10);
            Assert.True(coordinator.ChooseSource(CaptureSource.Window, false, target));
            coordinator.ConfirmDisclosure();
            coordinator.CompleteMockConnection(NowUtc);
            coordinator.Interrupt(SessionFailureCode.CaptureSourceLost, NowUtc.AddSeconds(17));
            coordinator.BeginStopping(NowUtc.AddSeconds(30));
            coordinator.CompleteStopping();

            Assert.Equal(1, historyChanged);
            var record = Assert.Single(store.HistoryRecords);
            Assert.Equal("example-provider-a/example-a-guided", record.ModelId);
            Assert.Equal(HistoryCaptureKind.Window, record.CaptureKind);
            Assert.Equal(TimeSpan.FromSeconds(17), record.CumulativeActiveDuration);
            Assert.Equal(TimeZoneInfo.Local.Id, record.TimeZoneId);
        }

        using (var restarted = NewState())
        {
            var record = Assert.Single(restarted.HistoryRecords);
            Assert.Equal("Interrupted", HistoryViewLogic.ResolveSessionStatus(record).Label);
            Assert.Equal(NowUtc.AddSeconds(30), record.EndedAtUtc);
            Assert.True(restarted.SelectHistorySession(record.Id));
            restarted.PruneHistory(NowUtc.AddSeconds(30).AddDays(90).AddTicks(1));
            Assert.Empty(restarted.HistoryRecords);
            Assert.Null(restarted.SelectedHistorySessionId);
        }

        File.Move(DatabasePath, DatabasePath + ".moved");
    }

    [Fact]
    public void InMemoryRepository_UsesSameRetentionAndStartTimeOrdering()
    {
        using var repository = new InMemoryHistoryRepository();
        var cutoff = HistoryRetention.GetCutoffUtc(NowUtc);
        Assert.True(repository.TrySaveSession(CreateRecord("expired", cutoff.AddTicks(-1)), cutoff, out _));
        Assert.True(repository.TrySaveSession(CreateRecord("new", NowUtc), cutoff, out _));
        Assert.True(repository.TrySaveSession(CreateRecord("boundary", cutoff), cutoff, out _));
        Assert.Equal(new[] { "new", "boundary" }, repository.LoadRecent(NowUtc).Select(record => record.Id));
        Assert.Equal(1, repository.PruneExpired(NowUtc.AddTicks(1)));
    }

    private MockUiStateStore NewState() => new(NullUserPreferencesStore.Instance, catalogService: null,
        historyRepository: new SqliteHistoryRepository(DatabasePath), historyClock: new FixedClock(NowUtc));

    private SqliteConnection OpenInspectionConnection()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        connection.Open();
        return connection;
    }

    private long CountRows(string sql)
    {
        using var connection = OpenInspectionConnection();
        using var command = connection.CreateCommand();
        command.CommandText = sql;
        return (long)command.ExecuteScalar()!;
    }

    private static string[] ReadNames(SqliteCommand command)
    {
        using var reader = command.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            names.Add(reader.GetString(0));
        }

        return names.ToArray();
    }

    private static HistoryRecord CreateRecord(string id, DateTimeOffset end, string timeZoneId = "Asia/Kolkata") => new(
        id, end.AddMinutes(-3), end, timeZoneId, TimeSpan.FromSeconds(37).Add(TimeSpan.FromTicks(3)),
        "example-provider-a/example-a-guided", HistoryCaptureKind.Window,
        [
            new(end.AddMinutes(-3), HistoryLifecycleKind.SessionActivated),
            new(end.AddMinutes(-3), HistoryLifecycleKind.ConnectionSucceeded),
            new(end.AddMinutes(-1), HistoryLifecycleKind.SessionInterrupted),
            new(end, HistoryLifecycleKind.SessionEnded)
        ]);

    public void Dispose() => _directory.Delete(recursive: true);

    private sealed class FixedClock(DateTimeOffset nowUtc) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => nowUtc;
    }
}
