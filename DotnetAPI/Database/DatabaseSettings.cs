using Microsoft.Data.Sqlite;

namespace DotnetAPI.Database;

/// <summary>
/// Resolved database location. Built once at startup from the "Database" config section.
/// </summary>
public sealed class DatabaseSettings
{
    public required string DatabaseFilePath { get; init; }
    public required string ConnectionString { get; init; }

    /// <summary>
    /// Builds settings from configuration.
    /// Database:Path (default "expenses.db") may contain environment variables such as
    /// %USERPROFILE%; once expanded, a relative path is resolved against the content root.
    /// Absolute paths in config are used as-is.
    /// </summary>
    public static DatabaseSettings FromConfiguration(IConfiguration configuration, string contentRootPath)
    {
        var dbPath = configuration["Database:Path"] is { Length: > 0 } p ? p : "expenses.db";

        return Create(Path.GetFullPath(Environment.ExpandEnvironmentVariables(dbPath), contentRootPath));
    }

    public static DatabaseSettings Create(string databaseFilePath) => new()
    {
        DatabaseFilePath = databaseFilePath,
        ConnectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databaseFilePath,
            // Microsoft.Data.Sqlite runs PRAGMA foreign_keys = ON every time a connection opens.
            ForeignKeys = true
        }.ToString()
    };
}
