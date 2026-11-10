using System.Security.Cryptography;
using Dapper;
using DotnetAPI.Database;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Tests;

public class MigrationBackupTests : IDisposable
{
    private readonly TestDatabase _db = new(initialize: false);
    private readonly MigrationRunner _runner = TestDatabase.NewRunner();

    public void Dispose() => _db.Dispose();

    private static readonly Migration M1 = new(1, "create_log", "CREATE TABLE Log (Version INTEGER NOT NULL); INSERT INTO Log VALUES (1);");
    private static readonly Migration M2 = new(2, "second", "INSERT INTO Log VALUES (2);");
    private static readonly Migration M3 = new(3, "third", "INSERT INTO Log VALUES (3);");

    private const string AutomaticName = @"^expenses-pre-v(\d{3})-\d{8}-\d{6}(_\d+)?\.db$";

    [Fact]
    public void NoBackup_WhenNothingIsPending()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1]);   // brand-new DB: nothing to back up
        Assert.Empty(_db.BackupFileNames());

        _runner.Migrate(_db.Settings.ConnectionString, [M1]);   // up to date

        Assert.Empty(_db.BackupFileNames());
    }

    [Fact]
    public void Backup_IsCreated_WhenMigrationsArePending_NamedForTargetVersion_AndHoldsPreMigrationState()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1]);

        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]);

        var backup = Assert.Single(_db.BackupFileNames());
        Assert.Matches(AutomaticName, backup);
        Assert.StartsWith("expenses-pre-v003-", backup);   // target version, not the first pending one

        // The backup is a valid SQLite DB containing the state before 2 and 3 ran.
        var backupConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(_db.BackupDirectory, backup),
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();
        using var c = new SqliteConnection(backupConnectionString);
        c.Open();
        Assert.Equal([1], c.Query<int>("SELECT Version FROM SchemaVersion"));
        Assert.Equal([1], c.Query<int>("SELECT Version FROM Log"));
        Assert.Equal("ok", c.ExecuteScalar<string>("PRAGMA integrity_check"));
    }

    [Fact]
    public void NoBackup_ForBrandNewEmptyDatabase()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2]);

        Assert.Empty(_db.BackupFileNames());
    }

    [Fact]
    public void BackupFailure_AbortsMigration_AndLeavesDatabaseUntouched()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1]);
        SqliteConnection.ClearAllPools();
        var hashBefore = Hash(_db.FilePath);

        // A *file* named "backups" makes the backup folder impossible to create.
        File.WriteAllText(_db.BackupDirectory, "in the way");

        var ex = Assert.Throws<InvalidOperationException>(() => _runner.Migrate(_db.Settings.ConnectionString, [M1, M2]));

        Assert.Contains("Could not back up the database", ex.Message);
        Assert.Contains("No migrations were applied", ex.Message);

        SqliteConnection.ClearAllPools();
        Assert.Equal(hashBefore, Hash(_db.FilePath));   // not a byte changed
        using var c = _db.Open();
        Assert.Equal([1], c.Query<int>("SELECT Version FROM SchemaVersion"));
    }

    [Fact]
    public void Pruning_KeepsTenMostRecentAutomaticBackups_AndNeverTouchesManualOnes()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1]);
        Directory.CreateDirectory(_db.BackupDirectory);

        // 12 older automatic backups (Jan 1..12, 2025)
        var oldAutomatic = Enumerable.Range(1, 12)
            .Select(day => $"expenses-pre-v002-202501{day:D2}-120000.db")
            .ToList();
        // Files that must survive: manual backups, other databases, near-miss names.
        string[] untouchable =
        [
            "expenses-20261110-210306.db",          // the user's manual backup
            "expenses-before-big-change.db",
            "expenses-pre-v002-oops.db",
            "expenses-pre-v002-20200101-000000.db.tmp",
            "other-pre-v002-20200101-000000.db",   // a different database's automatic backup
            "notes.txt"
        ];
        foreach (var name in oldAutomatic.Concat(untouchable))
            File.WriteAllText(Path.Combine(_db.BackupDirectory, name), "x");

        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2]);   // creates backup #13 (today)

        var remaining = _db.BackupFileNames();
        var automatic = remaining.Where(n => DatabaseBackups.IsAutomaticBackupName(_db.FilePath, n)).ToList();

        Assert.Equal(10, automatic.Count);
        Assert.Contains(automatic, n => n.StartsWith("expenses-pre-v002-2026"));   // the new one survived
        foreach (var pruned in oldAutomatic.Take(3))                                 // Jan 1-3 were the oldest
            Assert.DoesNotContain(pruned, remaining);
        foreach (var kept in oldAutomatic.Skip(3))
            Assert.Contains(kept, remaining);
        foreach (var name in untouchable)
            Assert.Contains(name, remaining);
    }

    [Fact]
    public void TwoBackupsInTheSameSecond_DoNotOverwriteEachOther()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1]);
        var now = new DateTime(2026, 11, 10, 21, 30, 0);

        using var c = _db.Open();
        var first = DatabaseBackups.Create(c, _db.FilePath, 2, now);
        var second = DatabaseBackups.Create(c, _db.FilePath, 2, now);

        Assert.Equal("expenses-pre-v002-20261110-213000.db", Path.GetFileName(first));
        Assert.Equal("expenses-pre-v002-20261110-213000_2.db", Path.GetFileName(second));
        Assert.True(DatabaseBackups.IsAutomaticBackupName(_db.FilePath, Path.GetFileName(second)));
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));
}
