using Dapper;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Tests;

/// <summary>Migration 003: the Users table used by the Identity user store.</summary>
public class Migration003Tests : IDisposable
{
    // Fully migrated to the latest version on creation.
    private readonly TestDatabase _db = new();

    public void Dispose() => _db.Dispose();

    /// <summary>
    /// Writes a row straight into Users with plain SQL, bypassing Identity, to test the
    /// table's constraints and defaults only. 'hash' is a placeholder, not a real password
    /// hash; real users are created through UserManager, which hashes the password.
    /// </summary>
    private static void InsertRawUser(SqliteConnection c, string email) => c.Execute("""
        INSERT INTO Users (Email, NormalizedEmail, PasswordHash, SecurityStamp, ConcurrencyStamp, CreatedAt)
        VALUES (@Email, @Normalized, 'hash', 'stamp', 'concurrency', '2026-11-26T10:00:00.000Z')
        """, new { Email = email, Normalized = email.ToUpperInvariant() });

    [Fact]
    public void UsersTable_AcceptsAUser_WithDefaults()
    {
        using var c = _db.Open();
        InsertRawUser(c, "alice@example.test");

        var user = c.QuerySingle("SELECT EmailConfirmed, LockoutEnabled, AccessFailedCount, LockoutEnd FROM Users");
        Assert.Equal(0L, (long)user.EmailConfirmed);
        Assert.Equal(1L, (long)user.LockoutEnabled);
        Assert.Equal(0L, (long)user.AccessFailedCount);
        Assert.Null(user.LockoutEnd);
    }

    [Fact]
    public void SameEmail_DifferentCase_IsRejected()
    {
        using var c = _db.Open();
        InsertRawUser(c, "bob@example.test");

        var ex = Assert.Throws<SqliteException>(() => InsertRawUser(c, "BOB@example.test"));
        Assert.Contains("UNIQUE", ex.Message);
    }
}
