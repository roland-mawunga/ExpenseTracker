using System.Globalization;
using Dapper;
using DotnetAPI.Database;
using DotnetAPI.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Data.Sqlite;

namespace DotnetAPI.Repositories;

/// <summary>
/// ASP.NET Core Identity user store for the Users table (migration 003), using Dapper.
/// UserManager does the real work (password hashing, validation, lockout rules) and calls
/// this class only to read and write user rows. The email doubles as the user name.
/// </summary>
public sealed class DapperUserStore :
    IUserEmailStore<AppUser>,
    IUserPasswordStore<AppUser>,
    IUserSecurityStampStore<AppUser>,
    IUserLockoutStore<AppUser>
{
    // SQLITE_CONSTRAINT_UNIQUE: a second account tried to use an email already taken.
    private const int SqliteUniqueConstraintFailed = 2067;

    private const string SelectUser = """
        SELECT Id, Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp,
               ConcurrencyStamp, LockoutEnabled, LockoutEnd, AccessFailedCount, CreatedAt
        FROM Users
        """;

    private readonly string _connectionString;
    private readonly IdentityErrorDescriber _errors;

    public DapperUserStore(DatabaseSettings settings, IdentityErrorDescriber errors)
    {
        _connectionString = settings.ConnectionString;
        _errors = errors;
    }

    private SqliteConnection CreateConnection() => new(_connectionString);

    // ---------- Create / update / delete ----------

    public async Task<IdentityResult> CreateAsync(AppUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);
        // UserManager.CreateAsync(user, password) sets the hash before calling us.
        if (string.IsNullOrEmpty(user.PasswordHash))
            throw new InvalidOperationException("Users must be created with a password.");

        user.CreatedAt = DateTime.UtcNow;

        using var db = CreateConnection();
        try
        {
            user.Id = await db.ExecuteScalarAsync<int>(new CommandDefinition("""
                INSERT INTO Users (Email, NormalizedEmail, EmailConfirmed, PasswordHash, SecurityStamp,
                                   ConcurrencyStamp, LockoutEnabled, LockoutEnd, AccessFailedCount, CreatedAt)
                VALUES (@Email, @NormalizedEmail, @EmailConfirmed, @PasswordHash, @SecurityStamp,
                        @ConcurrencyStamp, @LockoutEnabled, @LockoutEnd, @AccessFailedCount, @CreatedAt)
                RETURNING Id
                """, ToParameters(user), cancellationToken: ct));
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SqliteUniqueConstraintFailed)
        {
            // Two sign-ups for the same email at the same moment both pass UserManager's
            // duplicate check; the unique index stops the second one.
            return IdentityResult.Failed(_errors.DuplicateEmail(user.Email));
        }

        return IdentityResult.Success;
    }

    /// <summary>
    /// Saves changes only if nobody else saved this user since it was loaded (the row's
    /// ConcurrencyStamp still matches); otherwise fails instead of overwriting their change.
    /// </summary>
    public async Task<IdentityResult> UpdateAsync(AppUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        var newStamp = Guid.NewGuid().ToString();
        var parameters = new DynamicParameters(ToParameters(user));
        parameters.Add("NewConcurrencyStamp", newStamp);

        using var db = CreateConnection();
        int updated;
        try
        {
            updated = await db.ExecuteAsync(new CommandDefinition("""
                UPDATE Users
                SET Email = @Email, NormalizedEmail = @NormalizedEmail, EmailConfirmed = @EmailConfirmed,
                    PasswordHash = @PasswordHash, SecurityStamp = @SecurityStamp,
                    ConcurrencyStamp = @NewConcurrencyStamp, LockoutEnabled = @LockoutEnabled,
                    LockoutEnd = @LockoutEnd, AccessFailedCount = @AccessFailedCount
                WHERE Id = @Id AND ConcurrencyStamp = @ConcurrencyStamp
                """, parameters, cancellationToken: ct));
        }
        catch (SqliteException ex) when (ex.SqliteExtendedErrorCode == SqliteUniqueConstraintFailed)
        {
            return IdentityResult.Failed(_errors.DuplicateEmail(user.Email));
        }

        if (updated == 0)
            return IdentityResult.Failed(_errors.ConcurrencyFailure());

        user.ConcurrencyStamp = newStamp;
        return IdentityResult.Success;
    }

    public async Task<IdentityResult> DeleteAsync(AppUser user, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(user);

        using var db = CreateConnection();
        var deleted = await db.ExecuteAsync(new CommandDefinition(
            "DELETE FROM Users WHERE Id = @Id AND ConcurrencyStamp = @ConcurrencyStamp",
            new { user.Id, user.ConcurrencyStamp }, cancellationToken: ct));

        return deleted == 0 ? IdentityResult.Failed(_errors.ConcurrencyFailure()) : IdentityResult.Success;
    }

    // ---------- Lookups ----------

    public Task<AppUser?> FindByIdAsync(string userId, CancellationToken ct) =>
        int.TryParse(userId, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? QueryUserAsync($"{SelectUser} WHERE Id = @Value", id, ct)
            : Task.FromResult<AppUser?>(null);

    public Task<AppUser?> FindByEmailAsync(string normalizedEmail, CancellationToken ct) =>
        QueryUserAsync($"{SelectUser} WHERE NormalizedEmail = @Value", normalizedEmail, ct);

    // The email is the user name, so a name lookup is an email lookup.
    public Task<AppUser?> FindByNameAsync(string normalizedUserName, CancellationToken ct) =>
        FindByEmailAsync(normalizedUserName, ct);

    private async Task<AppUser?> QueryUserAsync(string sql, object value, CancellationToken ct)
    {
        using var db = CreateConnection();
        var row = await db.QuerySingleOrDefaultAsync<UserRow>(
            new CommandDefinition(sql, new { Value = value }, cancellationToken: ct));
        return row?.ToUser();
    }

    // ---------- Properties UserManager reads and sets (saved by the next UpdateAsync) ----------

    public Task<string> GetUserIdAsync(AppUser user, CancellationToken ct) =>
        Task.FromResult(user.Id.ToString(CultureInfo.InvariantCulture));

    public Task<string?> GetUserNameAsync(AppUser user, CancellationToken ct) => Task.FromResult<string?>(user.Email);
    public Task SetUserNameAsync(AppUser user, string? userName, CancellationToken ct) => Set(() => user.Email = userName ?? "");
    public Task<string?> GetNormalizedUserNameAsync(AppUser user, CancellationToken ct) => Task.FromResult<string?>(user.NormalizedEmail);
    public Task SetNormalizedUserNameAsync(AppUser user, string? normalizedName, CancellationToken ct) => Set(() => user.NormalizedEmail = normalizedName ?? "");

    public Task<string?> GetEmailAsync(AppUser user, CancellationToken ct) => Task.FromResult<string?>(user.Email);
    public Task SetEmailAsync(AppUser user, string? email, CancellationToken ct) => Set(() => user.Email = email ?? "");
    public Task<string?> GetNormalizedEmailAsync(AppUser user, CancellationToken ct) => Task.FromResult<string?>(user.NormalizedEmail);
    public Task SetNormalizedEmailAsync(AppUser user, string? normalizedEmail, CancellationToken ct) => Set(() => user.NormalizedEmail = normalizedEmail ?? "");
    public Task<bool> GetEmailConfirmedAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.EmailConfirmed);
    public Task SetEmailConfirmedAsync(AppUser user, bool confirmed, CancellationToken ct) => Set(() => user.EmailConfirmed = confirmed);

    public Task<string?> GetPasswordHashAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.PasswordHash);
    public Task SetPasswordHashAsync(AppUser user, string? passwordHash, CancellationToken ct) => Set(() => user.PasswordHash = passwordHash);
    public Task<bool> HasPasswordAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.PasswordHash is not null);

    public Task<string?> GetSecurityStampAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.SecurityStamp);
    public Task SetSecurityStampAsync(AppUser user, string stamp, CancellationToken ct) => Set(() => user.SecurityStamp = stamp);

    public Task<DateTimeOffset?> GetLockoutEndDateAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.LockoutEnd);
    public Task SetLockoutEndDateAsync(AppUser user, DateTimeOffset? lockoutEnd, CancellationToken ct) => Set(() => user.LockoutEnd = lockoutEnd);
    public Task<int> IncrementAccessFailedCountAsync(AppUser user, CancellationToken ct) => Task.FromResult(++user.AccessFailedCount);
    public Task ResetAccessFailedCountAsync(AppUser user, CancellationToken ct) => Set(() => user.AccessFailedCount = 0);
    public Task<int> GetAccessFailedCountAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.AccessFailedCount);
    public Task<bool> GetLockoutEnabledAsync(AppUser user, CancellationToken ct) => Task.FromResult(user.LockoutEnabled);
    public Task SetLockoutEnabledAsync(AppUser user, bool enabled, CancellationToken ct) => Set(() => user.LockoutEnabled = enabled);

    private static Task Set(Action assign)
    {
        assign();
        return Task.CompletedTask;
    }

    public void Dispose() { }   // nothing held open: each call opens and closes its own connection

    // ---------- Row mapping ----------

    private static object ToParameters(AppUser user) => new
    {
        user.Id,
        user.Email,
        user.NormalizedEmail,
        user.EmailConfirmed,
        user.PasswordHash,
        user.SecurityStamp,
        user.ConcurrencyStamp,
        user.LockoutEnabled,
        LockoutEnd = user.LockoutEnd is { } end ? DbValueConverter.ToDbUtcTimestamp(end.UtcDateTime) : null,
        user.AccessFailedCount,
        CreatedAt = DbValueConverter.ToDbUtcTimestamp(user.CreatedAt)
    };

    /// <summary>Raw shape of a Users row as stored in SQLite.</summary>
    private sealed class UserRow
    {
        public long Id { get; set; }
        public string Email { get; set; } = string.Empty;
        public string NormalizedEmail { get; set; } = string.Empty;
        public long EmailConfirmed { get; set; }
        public string PasswordHash { get; set; } = string.Empty;
        public string SecurityStamp { get; set; } = string.Empty;
        public string ConcurrencyStamp { get; set; } = string.Empty;
        public long LockoutEnabled { get; set; }
        public string? LockoutEnd { get; set; }
        public long AccessFailedCount { get; set; }
        public string CreatedAt { get; set; } = string.Empty;

        public AppUser ToUser() => new()
        {
            Id = (int)Id,
            Email = Email,
            NormalizedEmail = NormalizedEmail,
            EmailConfirmed = EmailConfirmed != 0,
            PasswordHash = PasswordHash,
            SecurityStamp = SecurityStamp,
            ConcurrencyStamp = ConcurrencyStamp,
            LockoutEnabled = LockoutEnabled != 0,
            LockoutEnd = LockoutEnd is null ? null : new DateTimeOffset(DbValueConverter.FromDbUtcTimestamp(LockoutEnd)),
            AccessFailedCount = (int)AccessFailedCount,
            CreatedAt = DbValueConverter.FromDbUtcTimestamp(CreatedAt)
        };
    }
}
