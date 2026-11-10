using DotnetAPI.Database;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotnetAPI.Tests;

/// <summary>
/// A throwaway SQLite file, "expenses.db", in its own temp folder (so automatic backups land
/// in a private "backups" folder). By default it is fully migrated and seeded, like a real startup.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    public string Directory { get; }
    public string FilePath { get; }
    public string BackupDirectory => Path.Combine(Directory, "backups");
    public DatabaseSettings Settings { get; }

    public TestDatabase(bool initialize = true)
    {
        Directory = Path.Combine(Path.GetTempPath(), $"expenses-test-{Guid.NewGuid():N}");
        System.IO.Directory.CreateDirectory(Directory);
        FilePath = Path.Combine(Directory, "expenses.db");
        Settings = DatabaseSettings.Create(FilePath);

        if (initialize)
            new DatabaseBootstrap(Settings, NewRunner()).Initialize();
    }

    public static MigrationRunner NewRunner() => new(NullLogger<MigrationRunner>.Instance);

    public SqliteConnection Open()
    {
        var connection = new SqliteConnection(Settings.ConnectionString);
        connection.Open();
        return connection;
    }

    public string[] BackupFileNames() =>
        System.IO.Directory.Exists(BackupDirectory)
            ? System.IO.Directory.GetFiles(BackupDirectory).Select(p => Path.GetFileName(p)).OrderBy(n => n).ToArray()
            : [];

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { System.IO.Directory.Delete(Directory, recursive: true); } catch (IOException) { /* best effort */ }
    }
}
