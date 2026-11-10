using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Database;

public class DatabaseBootstrap
{
    private readonly DatabaseSettings _settings;
    private readonly MigrationRunner _migrationRunner;

    public DatabaseBootstrap(DatabaseSettings settings, MigrationRunner migrationRunner)
    {
        _settings = settings;
        _migrationRunner = migrationRunner;
    }

    public void Initialize()
    {
        // Make sure the data folder exists; SQLite creates the file but not its directory.
        var directory = Path.GetDirectoryName(_settings.DatabaseFilePath);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);

        _migrationRunner.Migrate(_settings.ConnectionString, MigrationCatalog.LoadEmbedded());

        using var connection = new SqliteConnection(_settings.ConnectionString);
        connection.Open();
        SeedDefaultCategories(connection);
    }

    private void SeedDefaultCategories(IDbConnection db)
    {
        var count = db.ExecuteScalar<int>("SELECT COUNT(*) FROM Categories");
        if (count > 0) return;

        var categories = new[]
        {
            new { Name = "Food & Drink",    Keywords = "restaurant,cafe,mcd,kfc,spur,nandos,uber eats,mr d", Color = "#F97316" },
            new { Name = "Transport",       Keywords = "uber,bolt,fuel,petrol,parking,toll",                  Color = "#3B82F6" },
            new { Name = "Groceries",       Keywords = "checkers,woolworths,pick n pay,spar,shoprite,clicks", Color = "#22C55E" },
            new { Name = "Entertainment",   Keywords = "netflix,spotify,dstv,showmax,steam,gaming",           Color = "#A855F7" },
            new { Name = "Transfers",       Keywords = "transfer,payment,eft,zapper,snapscan",                Color = "#EAB308" },
        };

        db.Execute("INSERT INTO Categories (Name, Keywords, Color) VALUES (@Name, @Keywords, @Color)", categories);
    }
}
