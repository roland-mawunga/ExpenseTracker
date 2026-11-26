using Dapper;
using DotnetAPI.Database;

namespace DotnetAPI.Tests;

public class MigrationRunnerTests : IDisposable
{
    private readonly TestDatabase _db = new(initialize: false);
    private readonly MigrationRunner _runner = TestDatabase.NewRunner();

    public void Dispose() => _db.Dispose();

    // Each migration appends its version to a log table, so the log records execution order.
    private static readonly Migration M1 = new(1, "create_log", "CREATE TABLE Log (Seq INTEGER PRIMARY KEY AUTOINCREMENT, Version INTEGER NOT NULL); INSERT INTO Log (Version) VALUES (1);");
    private static readonly Migration M2 = new(2, "second", "INSERT INTO Log (Version) VALUES (2);");
    private static readonly Migration M3 = new(3, "third", "INSERT INTO Log (Version) VALUES (3);");

    private List<int> ExecutionLog()
    {
        using var c = _db.Open();
        return c.Query<int>("SELECT Version FROM Log ORDER BY Seq").ToList();
    }

    private List<int> RecordedVersions()
    {
        using var c = _db.Open();
        return c.Query<int>("SELECT Version FROM SchemaVersion ORDER BY Version").ToList();
    }

    [Fact]
    public void AppliesMigrationsInVersionOrder_RegardlessOfInputOrder()
    {
        var applied = _runner.Migrate(_db.Settings.ConnectionString, [M3, M1, M2]);

        Assert.Equal([1, 2, 3], applied.Select(m => m.Version));
        Assert.Equal([1, 2, 3], ExecutionLog());
        Assert.Equal([1, 2, 3], RecordedVersions());
    }

    [Fact]
    public void RunningAgain_AppliesNothing()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]);

        var second = _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]);

        Assert.Empty(second);
        Assert.Equal([1, 2, 3], ExecutionLog());   // nothing ran twice
    }

    [Fact]
    public void OnlyNewMigrationsAreApplied()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2]);

        var applied = _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]);

        Assert.Equal([3], applied.Select(m => m.Version));
        Assert.Equal([1, 2, 3], ExecutionLog());
    }

    [Fact]
    public void FailingMigration_RollsBackEntirely_AndIsNotRecorded()
    {
        var broken = new Migration(2, "broken", "INSERT INTO Log (Version) VALUES (2); SELECT * FROM no_such_table;");

        Assert.ThrowsAny<Exception>(() => _runner.Migrate(_db.Settings.ConnectionString, [M1, broken, M3]));

        Assert.Equal([1], ExecutionLog());          // the INSERT inside the failed migration was rolled back
        Assert.Equal([1], RecordedVersions());      // and 3 never ran
    }

    [Fact]
    public void ForeignKeyViolation_RollsBackMigration()
    {
        var parent = new Migration(1, "tables", "CREATE TABLE P (Id INTEGER PRIMARY KEY); CREATE TABLE C (PId INTEGER REFERENCES P(Id));");
        var orphan = new Migration(2, "orphan", "INSERT INTO C VALUES (42);");

        var ex = Assert.Throws<InvalidOperationException>(() => _runner.Migrate(_db.Settings.ConnectionString, [parent, orphan]));

        Assert.Contains("foreign key", ex.Message);
        Assert.Equal([1], RecordedVersions());
    }

    [Fact]
    public void PreExistingForeignKeyViolations_DoNotBlockUnrelatedMigrations()
    {
        var parent = new Migration(1, "tables", "CREATE TABLE P (Id INTEGER PRIMARY KEY); CREATE TABLE C (PId INTEGER REFERENCES P(Id));");
        _runner.Migrate(_db.Settings.ConnectionString, [parent]);
        using (var c = _db.Open())
        {
            c.Execute("PRAGMA foreign_keys = OFF");
            c.Execute("INSERT INTO C VALUES (42)");   // legacy orphan
        }

        var applied = _runner.Migrate(_db.Settings.ConnectionString, [parent, new Migration(2, "unrelated", "CREATE TABLE Other (X INTEGER);")]);

        Assert.Equal([2], applied.Select(m => m.Version));
    }

    [Fact]
    public void PendingMigrationOlderThanCurrentVersion_IsRejected()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1, M3]);

        Assert.Throws<InvalidOperationException>(() => _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]));
    }

    [Fact]
    public void DatabaseNewerThanBuild_IsRejected()
    {
        _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, M3]);

        Assert.Throws<InvalidOperationException>(() => _runner.Migrate(_db.Settings.ConnectionString, [M1, M2]));
    }

    [Fact]
    public void DuplicateVersions_AreRejected()
    {
        var dup = new Migration(2, "also_two", "SELECT 1;");

        Assert.Throws<InvalidOperationException>(() => _runner.Migrate(_db.Settings.ConnectionString, [M1, M2, dup]));
    }

    [Fact]
    public void EmbeddedCatalog_ContainsNumberedMigrationsInOrder()
    {
        var migrations = MigrationCatalog.LoadEmbedded();

        // Numbered 1..N with no gaps.
        Assert.Equal(Enumerable.Range(1, migrations.Count), migrations.Select(m => m.Version));
        Assert.Equal("initial", migrations[0].Name);
        Assert.All(migrations, m => Assert.False(string.IsNullOrWhiteSpace(m.Sql)));
    }

    [Theory]
    [InlineData("1_x.sql")]
    [InlineData("002-missing-underscore.sql")]
    [InlineData("003_name.txt")]
    public void BadMigrationFileNames_AreRejected(string fileName)
    {
        // "1_x.sql" is valid; everything else must throw.
        if (fileName == "1_x.sql")
            Assert.Equal(1, MigrationCatalog.Parse(fileName, "").Version);
        else
            Assert.Throws<InvalidOperationException>(() => MigrationCatalog.Parse(fileName, ""));
    }
}
