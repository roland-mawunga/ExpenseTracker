using System.Data;
using Dapper;
using DotnetAPI.Database;
using DotnetAPI.Models;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Repositories;

public class TransactionRepository
{
    private readonly string _connectionString;

    public TransactionRepository(DatabaseSettings settings)
    {
        _connectionString = settings.ConnectionString;
    }

    private IDbConnection CreateConnection() => new SqliteConnection(_connectionString);

    public IEnumerable<Transaction> GetAll()
    {
        using var db = CreateConnection();
        var sql = @"
            SELECT t.Id, t.Date, t.Description, t.AmountCents, t.Type, t.CategoryId, t.Notes, t.ImportedAt,
                   c.Name as CategoryName, c.Color as CategoryColor
            FROM Transactions t
            LEFT JOIN Categories c ON t.CategoryId = c.Id
            ORDER BY t.Date DESC";
        return db.Query<TransactionRow>(sql).Select(ToTransaction).ToList();
    }

    public void BulkInsert(IEnumerable<Transaction> transactions)
    {
        using var db = CreateConnection();
        var sql = @"INSERT INTO Transactions (Date, Description, AmountCents, Type, CategoryId, ImportedAt)
                    VALUES (@Date, @Description, @AmountCents, @Type, @CategoryId, @ImportedAt)";
        db.Execute(sql, transactions.Select(t => new
        {
            Date = DbValueConverter.ToDbDate(t.Date),
            t.Description,
            AmountCents = DbValueConverter.ToCents(t.Amount),
            t.Type,
            t.CategoryId,
            ImportedAt = DbValueConverter.ToDbUtcTimestamp(t.ImportedAt)
        }));
    }

    /// <returns>false if no transaction with that id exists.</returns>
    public bool UpdateCategory(int id, int? categoryId)
    {
        using var db = CreateConnection();
        return db.Execute("UPDATE Transactions SET CategoryId = @CategoryId WHERE Id = @Id", new { Id = id, CategoryId = categoryId }) > 0;
    }

    /// <returns>false if no transaction with that id exists.</returns>
    public bool UpdateNotes(int id, string? notes)
    {
        using var db = CreateConnection();
        return db.Execute("UPDATE Transactions SET Notes = @Notes WHERE Id = @Id", new { Id = id, Notes = notes }) > 0;
    }

    /// <returns>false if no transaction with that id exists.</returns>
    public bool Delete(int id)
    {
        using var db = CreateConnection();
        return db.Execute("DELETE FROM Transactions WHERE Id = @Id", new { Id = id }) > 0;
    }

    private static Transaction ToTransaction(TransactionRow row) => new()
    {
        Id = (int)row.Id,
        Date = DbValueConverter.FromDbDate(row.Date),
        Description = row.Description,
        Amount = DbValueConverter.FromCents(row.AmountCents),
        Type = row.Type,
        CategoryId = (int?)row.CategoryId,
        CategoryName = row.CategoryName,
        CategoryColor = row.CategoryColor,
        Notes = row.Notes,
        ImportedAt = DbValueConverter.FromDbUtcTimestamp(row.ImportedAt)
    };

    /// <summary>Raw shape of a Transactions row as stored in SQLite.</summary>
    private sealed class TransactionRow
    {
        public long Id { get; set; }
        public string Date { get; set; } = string.Empty;
        public string Description { get; set; } = string.Empty;
        public long AmountCents { get; set; }
        public string Type { get; set; } = string.Empty;
        public long? CategoryId { get; set; }
        public string? CategoryName { get; set; }
        public string? CategoryColor { get; set; }
        public string? Notes { get; set; }
        public string ImportedAt { get; set; } = string.Empty;
    }
}
