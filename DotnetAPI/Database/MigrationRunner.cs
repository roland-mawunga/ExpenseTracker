using System.Globalization;
using Dapper;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Database;

/// <summary>
/// Applies numbered SQL migrations in ascending order, each in its own transaction,
/// recording every applied version in the SchemaVersion table. Already-applied versions are skipped.
///
/// Migration SQL must not contain BEGIN/COMMIT: the runner owns the transaction.
/// Foreign keys are switched off while migrating (SQLite's recommended procedure for table
/// rebuilds) and PRAGMA foreign_key_check must pass before each migration commits.
/// </summary>
public sealed class MigrationRunner
{
    private readonly ILogger<MigrationRunner> _logger;

    public MigrationRunner(ILogger<MigrationRunner> logger)
    {
        _logger = logger;
    }

    /// <returns>The migrations applied by this call, in the order they were applied.</returns>
    public IReadOnlyList<Migration> Migrate(string connectionString, IEnumerable<Migration> migrations)
    {
        var ordered = Validate(migrations);

        using var connection = new SqliteConnection(connectionString);
        connection.Open();

        // Read-only until the backup exists: nothing is written to the database before that point.
        var appliedVersions = ReadAppliedVersions(connection);
        var current = appliedVersions.Count > 0 ? appliedVersions.Max() : 0;
        var latestKnown = ordered.Count > 0 ? ordered[^1].Version : 0;

        if (current > latestKnown)
            throw new InvalidOperationException(
                $"Database schema is at version {current}, but this build only knows migrations up to {latestKnown}. " +
                "Refusing to run against a newer database.");

        var pending = ordered.Where(m => !appliedVersions.Contains(m.Version)).ToList();

        var outOfOrder = pending.FirstOrDefault(m => m.Version < current);
        if (outOfOrder is not null)
            throw new InvalidOperationException(
                $"Migration {outOfOrder.Version:D3}_{outOfOrder.Name} is pending but the database is already at version {current}. " +
                "New migrations must have a higher number than every applied one.");

        if (pending.Count == 0)
        {
            _logger.LogInformation("Database schema is up to date at version {Version}", current);
            return [];
        }

        BackUpBeforeMigrating(connection, current, pending[^1].Version);

        // Must happen outside a transaction; inside one this PRAGMA is a no-op.
        connection.Execute("PRAGMA foreign_keys = OFF");
        try
        {
            connection.Execute("""
                CREATE TABLE IF NOT EXISTS SchemaVersion (
                    Version   INTEGER PRIMARY KEY,
                    Name      TEXT NOT NULL,
                    AppliedAt TEXT NOT NULL
                )
                """);

            foreach (var migration in pending)
                Apply(connection, migration);

            return pending;
        }
        finally
        {
            connection.Execute("PRAGMA foreign_keys = ON");
        }
    }

    private static HashSet<int> ReadAppliedVersions(SqliteConnection connection)
    {
        var tableExists = connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'SchemaVersion'") > 0;

        return tableExists
            ? connection.Query<int>("SELECT Version FROM SchemaVersion").ToHashSet()
            : [];
    }

    /// <summary>
    /// Takes a consistent backup before any pending migration runs. If that fails, nothing is
    /// migrated and startup fails. A brand-new database with no tables has nothing to protect.
    /// </summary>
    private void BackUpBeforeMigrating(SqliteConnection connection, int currentVersion, int targetVersion)
    {
        var databaseFilePath = connection.DataSource;
        if (string.IsNullOrEmpty(databaseFilePath))
        {
            _logger.LogInformation("In-memory or temporary database; skipping pre-migration backup");
            return;
        }

        var hasTables = connection.ExecuteScalar<long>(
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%'") > 0;
        if (!hasTables)
        {
            _logger.LogInformation("New empty database; skipping pre-migration backup");
            return;
        }

        string backupPath;
        try
        {
            backupPath = DatabaseBackups.Create(connection, databaseFilePath, targetVersion, DateTime.Now);
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not back up the database to '{DatabaseBackups.BackupDirectoryFor(databaseFilePath)}' before migrating " +
                $"from version {currentVersion} to {targetVersion}. No migrations were applied. " +
                $"Fix the problem (disk space, permissions, a file named 'backups' in the way) and restart. Cause: {ex.Message}",
                ex);
        }

        _logger.LogInformation(
            "Backed up database to {BackupPath} before migrating from version {CurrentVersion} to {TargetVersion}",
            backupPath, currentVersion, targetVersion);

        DatabaseBackups.Prune(databaseFilePath, DatabaseBackups.AutomaticBackupsToKeep, _logger);
    }

    private void Apply(SqliteConnection connection, Migration migration)
    {
        _logger.LogInformation("Applying migration {Version:D3}_{Name}", migration.Version, migration.Name);

        using var transaction = connection.BeginTransaction();

        // Data written while FKs were unenforced may already contain orphans. A migration may
        // leave those alone (or clean them up) but must not introduce new ones.
        var violationsBefore = ForeignKeyViolations(connection, transaction);

        connection.Execute(migration.Sql, transaction: transaction);

        var introduced = ForeignKeyViolations(connection, transaction).Except(violationsBefore).Count();
        if (introduced > 0)
            throw new InvalidOperationException(
                $"Migration {migration.Version:D3}_{migration.Name} introduced {introduced} foreign key violation(s); rolled back.");

        connection.Execute(
            "INSERT INTO SchemaVersion (Version, Name, AppliedAt) VALUES (@Version, @Name, @AppliedAt)",
            new
            {
                migration.Version,
                migration.Name,
                AppliedAt = DateTime.UtcNow.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture)
            },
            transaction);

        transaction.Commit();
    }

    private static HashSet<string> ForeignKeyViolations(SqliteConnection connection, SqliteTransaction transaction) =>
        connection.Query("PRAGMA foreign_key_check", transaction: transaction)
            .Select(v => $"{v.table}|{v.rowid}|{v.parent}|{v.fkid}")
            .ToHashSet();

    private static List<Migration> Validate(IEnumerable<Migration> migrations)
    {
        var ordered = migrations.OrderBy(m => m.Version).ToList();

        var invalid = ordered.FirstOrDefault(m => m.Version <= 0);
        if (invalid is not null)
            throw new InvalidOperationException($"Migration '{invalid.Name}' has invalid version {invalid.Version}; versions start at 1.");

        var duplicate = ordered.GroupBy(m => m.Version).FirstOrDefault(g => g.Count() > 1);
        if (duplicate is not null)
            throw new InvalidOperationException(
                $"Duplicate migration version {duplicate.Key}: {string.Join(", ", duplicate.Select(m => m.Name))}.");

        return ordered;
    }
}
