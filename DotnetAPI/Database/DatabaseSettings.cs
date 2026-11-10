using Microsoft.Data.Sqlite;

namespace DotnetAPI.Database;

/// <summary>
/// Resolved database locations. Built once at startup from the "Database" config section.
/// </summary>
public sealed class DatabaseSettings
{
    public required string DatabaseFilePath { get; init; }
    public required string ConnectionString { get; init; }
    public required string SchemaPath { get; init; }

    /// <summary>
    /// Builds settings from configuration.
    /// - Database:Path (default "expenses.db") may contain environment variables such as
    ///   %USERPROFILE%; once expanded, a relative path is resolved against the content root.
    /// - Database:SchemaPath (default "Database/schema.sql") is resolved against the app's
    ///   base directory, where the build copies schema.sql.
    /// Absolute paths in config are used as-is.
    /// </summary>
    public static DatabaseSettings FromConfiguration(IConfiguration configuration, string contentRootPath)
    {
        var section = configuration.GetSection("Database");
        var dbPath = section["Path"] is { Length: > 0 } p ? p : "expenses.db";
        var schemaPath = section["SchemaPath"] is { Length: > 0 } s ? s : Path.Combine("Database", "schema.sql");

        return Create(
            Path.GetFullPath(Environment.ExpandEnvironmentVariables(dbPath), contentRootPath),
            Path.GetFullPath(schemaPath, AppContext.BaseDirectory));
    }

    public static DatabaseSettings Create(string databaseFilePath, string schemaPath) => new()
    {
        DatabaseFilePath = databaseFilePath,
        ConnectionString = new SqliteConnectionStringBuilder { DataSource = databaseFilePath }.ToString(),
        SchemaPath = schemaPath
    };
}
