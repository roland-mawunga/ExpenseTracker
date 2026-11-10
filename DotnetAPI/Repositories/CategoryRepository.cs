using System.Data;
using Dapper;
using Microsoft.Data.Sqlite;
using DotnetAPI.Database;
using DotnetAPI.Models;

namespace DotnetAPI.Repositories;

public class CategoryRepository
{
    private readonly string _connectionString;

    public CategoryRepository(DatabaseSettings settings)
    {
        _connectionString = settings.ConnectionString;
    }

    private IDbConnection CreateConnection() => new SqliteConnection(_connectionString);

    public IEnumerable<Category> GetAll()
    {
        using var db = CreateConnection();
        return db.Query<Category>("SELECT * FROM Categories");
    }

    public Category? GetById(int id)
    {
        using var db = CreateConnection();
        return db.QueryFirstOrDefault<Category>("SELECT * FROM Categories WHERE Id = @Id", new { Id = id });
    }

    public bool Exists(int id)
    {
        using var db = CreateConnection();
        return db.ExecuteScalar<bool>("SELECT EXISTS(SELECT 1 FROM Categories WHERE Id = @Id)", new { Id = id });
    }

    public int Create(Category category)
    {
        using var db = CreateConnection();
        var sql = "INSERT INTO Categories (Name, Keywords, Color) VALUES (@Name, @Keywords, @Color) RETURNING Id";
        return db.ExecuteScalar<int>(sql, category);
    }

    /// <returns>false if no category with that id exists.</returns>
    public bool Update(Category category)
    {
        using var db = CreateConnection();
        var sql = "UPDATE Categories SET Name = @Name, Keywords = @Keywords, Color = @Color WHERE Id = @Id";
        return db.Execute(sql, category) > 0;
    }

    /// <returns>false if no category with that id exists.</returns>
    public bool Delete(int id)
    {
        using var db = CreateConnection();
        return db.Execute("DELETE FROM Categories WHERE Id = @Id", new { Id = id }) > 0;
    }
}
