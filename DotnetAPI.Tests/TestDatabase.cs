using DotnetAPI.Database;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Tests;

/// <summary>
/// A throwaway SQLite file with the real schema and default seed categories.
/// </summary>
public sealed class TestDatabase : IDisposable
{
    private readonly string _filePath;

    public DatabaseSettings Settings { get; }

    public TestDatabase()
    {
        _filePath = Path.Combine(Path.GetTempPath(), $"expenses-test-{Guid.NewGuid():N}.db");
        var schemaPath = Path.Combine(AppContext.BaseDirectory, "Database", "schema.sql");

        Settings = DatabaseSettings.Create(_filePath, schemaPath);
        new DatabaseBootstrap(Settings).Initialize();
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { File.Delete(_filePath); } catch (IOException) { /* best effort */ }
    }
}
