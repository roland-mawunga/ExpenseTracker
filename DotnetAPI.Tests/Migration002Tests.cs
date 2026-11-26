using Dapper;
using DotnetAPI.Database;
using DotnetAPI.Models;
using DotnetAPI.Repositories;

namespace DotnetAPI.Tests;

/// <summary>
/// Migration 002 against a database in the pre-migration format: REAL amounts,
/// 'yyyy-MM-dd HH:mm:ss' dates, ImportedAt without a Z, no SchemaVersion table.
/// </summary>
public class Migration002Tests : IDisposable
{
    private readonly TestDatabase _db = new(initialize: false);

    public void Dispose() => _db.Dispose();

    private void CreateLegacyDatabase()
    {
        using var c = _db.Open();
        c.Execute("PRAGMA foreign_keys = OFF");   // the old app never enabled them, so orphans exist
        c.Execute(MigrationCatalog.LoadEmbedded().Single(m => m.Version == 1).Sql);
        c.Execute("INSERT INTO Categories (Id, Name, Keywords) VALUES (1, 'Food', 'kfc')");

        // REAL literals exactly as the old code stored them. 19.99 and 0.1 are not exact in binary.
        c.Execute("""
            INSERT INTO Transactions (Id, Date, Description, Amount, Type, CategoryId, Notes, ImportedAt) VALUES
            (200, '2024-01-15 00:00:00', 'TEN CENTS',  0.1,      'debit',  1,    NULL,   '2026-07-07 17:29:57.8847887'),
            (201, '2024-02-29 00:00:00', 'NINETEEN',   19.99,    'debit',  NULL, 'note', '2026-09-07 08:05:01'),
            (202, '2024-12-31 13:45:00', 'BIG',        12345.67, 'credit', 99,   NULL,   '2026-10-04 23:59:59.9999999');
            """);
        // AUTOINCREMENT high-water mark above the max id (rows 203..250 were deleted at some point).
        c.Execute("UPDATE sqlite_sequence SET seq = 250 WHERE name = 'Transactions'");
    }

    private void MigrateToLatest() =>
        TestDatabase.NewRunner().Migrate(_db.Settings.ConnectionString, MigrationCatalog.LoadEmbedded());

    private sealed record Row(long Id, string Date, long AmountCents, long? CategoryId, string? Notes, string ImportedAt);

    private Dictionary<long, Row> Rows()
    {
        using var c = _db.Open();
        return c.Query<Row>("SELECT Id, Date, AmountCents, CategoryId, Notes, ImportedAt FROM Transactions").ToDictionary(r => r.Id);
    }

    [Fact]
    public void LegacyDatabase_UpgradesToVersion2()
    {
        CreateLegacyDatabase();

        var applied = TestDatabase.NewRunner().Migrate(_db.Settings.ConnectionString, MigrationCatalog.LoadEmbedded());

        // Later migrations run too; this test only cares that 001 and 002 ran first.
        Assert.Equal([1, 2], applied.Select(m => m.Version).Take(2));   // 001 is a no-op on existing tables
        Assert.Equal(3, Rows().Count);
    }

    [Theory]
    [InlineData(200, 10L)]        // 0.1
    [InlineData(201, 1999L)]      // 19.99
    [InlineData(202, 1234567L)]   // 12345.67
    public void Amounts_AreConvertedToExactCents(long id, long expectedCents)
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        Assert.Equal(expectedCents, Rows()[id].AmountCents);
    }

    [Fact]
    public void Dates_AreConvertedToIsoDateOnly()
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        var rows = Rows();
        Assert.Equal("2024-01-15", rows[200].Date);
        Assert.Equal("2024-02-29", rows[201].Date);
        Assert.Equal("2024-12-31", rows[202].Date);   // time part dropped
    }

    [Fact]
    public void ImportedAt_IsConvertedToIso8601Utc()
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        var rows = Rows();
        Assert.Equal("2026-07-07T17:29:57.884Z", rows[200].ImportedAt);   // truncated, not rounded
        Assert.Equal("2026-09-07T08:05:01.000Z", rows[201].ImportedAt);   // legacy value with no fraction
        Assert.Equal("2026-10-04T23:59:59.999Z", rows[202].ImportedAt);   // must not roll over to the 5th
    }

    [Fact]
    public void UnrecognisedImportedAt_FailsAndRollsBack()
    {
        CreateLegacyDatabase();
        using (var c = _db.Open())
            c.Execute("UPDATE Transactions SET ImportedAt = 'yesterday' WHERE Id = 201");

        Assert.ThrowsAny<Exception>(MigrateToLatest);

        using var check = _db.Open();
        Assert.Equal(1L, check.ExecuteScalar<long>("SELECT MAX(Version) FROM SchemaVersion"));        // 002 not recorded
        Assert.Contains("Amount", check.Query<string>("SELECT name FROM pragma_table_info('Transactions')"));   // old table intact
    }

    [Fact]
    public void OtherColumns_AndIds_ArePreserved_OrphanCategoryBecomesNull()
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        var rows = Rows();
        Assert.Equal(1, rows[200].CategoryId);
        Assert.Null(rows[201].CategoryId);
        Assert.Equal("note", rows[201].Notes);
        Assert.Null(rows[202].CategoryId);   // pointed at deleted category 99
    }

    [Fact]
    public void AutoincrementHighWaterMark_IsPreserved()
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        new TransactionRepository(_db.Settings).BulkInsert([NewTransaction(1m)]);

        Assert.Contains(251L, Rows().Keys);   // not 203, which would reuse a deleted id
    }

    [Fact]
    public void Schema_HasAmountCents_DateIndex_AndCascadingForeignKey()
    {
        CreateLegacyDatabase();
        MigrateToLatest();

        using var c = _db.Open();
        var columns = c.Query<string>("SELECT name FROM pragma_table_info('Transactions')").ToList();
        Assert.Contains("AmountCents", columns);
        Assert.DoesNotContain("Amount", columns);

        Assert.Contains("IX_Transactions_Date", c.Query<string>("SELECT name FROM pragma_index_list('Transactions')"));
        Assert.Contains("Date", c.Query<string>("SELECT name FROM pragma_index_info('IX_Transactions_Date')"));

        var fk = c.QuerySingle("SELECT \"table\" AS Parent, on_delete AS OnDelete FROM pragma_foreign_key_list('Transactions')");
        Assert.Equal("Categories", (string)fk.Parent);
        Assert.Equal("SET NULL", (string)fk.OnDelete);
    }

    // ---------- Behaviour after migration, through the repositories ----------

    [Fact]
    public void ForeignKeys_AreEnabledOnEveryConnection()
    {
        MigrateToLatest();

        using var first = _db.Open();
        using var second = _db.Open();
        Assert.Equal(1L, first.ExecuteScalar<long>("PRAGMA foreign_keys"));
        Assert.Equal(1L, second.ExecuteScalar<long>("PRAGMA foreign_keys"));
    }

    [Fact]
    public void DeletingCategory_SetsItsTransactionsToUncategorised()
    {
        using var fresh = new TestDatabase();   // migrated + seeded
        var categories = new CategoryRepository(fresh.Settings);
        var transactions = new TransactionRepository(fresh.Settings);
        var categoryId = categories.Create(new Category { Name = "Temp", Keywords = "", Color = "#000000" });

        transactions.BulkInsert([NewTransaction(5m, categoryId)]);
        Assert.True(categories.Delete(categoryId));

        var t = Assert.Single(transactions.GetAll());
        Assert.Null(t.CategoryId);
        Assert.Null(t.CategoryName);
    }

    [Fact]
    public void InsertingUnknownCategory_IsRejectedByDatabase()
    {
        using var fresh = new TestDatabase();

        Assert.ThrowsAny<Microsoft.Data.Sqlite.SqliteException>(() =>
            new TransactionRepository(fresh.Settings).BulkInsert([NewTransaction(1m, categoryId: 9999)]));
    }

    [Fact]
    public void Repository_WritesIsoFormats()
    {
        using var fresh = new TestDatabase();
        var imported = new DateTime(2026, 11, 10, 18, 30, 5, 123, DateTimeKind.Utc);
        new TransactionRepository(fresh.Settings).BulkInsert([NewTransaction(19.99m, date: new DateTime(2024, 3, 7), importedAt: imported)]);

        using var c = fresh.Open();
        var raw = c.QuerySingle("SELECT Date, AmountCents, ImportedAt FROM Transactions");
        Assert.Equal("2024-03-07", (string)raw.Date);
        Assert.Equal(1999L, (long)raw.AmountCents);
        Assert.Equal("2026-11-10T18:30:05.123Z", (string)raw.ImportedAt);
    }

    private static Transaction NewTransaction(decimal amount, int? categoryId = null, DateTime? date = null, DateTime? importedAt = null) => new()
    {
        Date = date ?? new DateTime(2024, 1, 1),
        Description = "TEST",
        Amount = amount,
        Type = "debit",
        CategoryId = categoryId,
        ImportedAt = importedAt ?? DateTime.UtcNow
    };
}
