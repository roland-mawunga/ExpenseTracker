namespace DotnetAPI.Models;

/// <summary>
/// An account, as stored in the Users table. Created and changed through Identity's
/// UserManager, never directly: it hashes passwords and keeps the stamps up to date.
/// Never return this from an API endpoint (it carries the password hash).
/// </summary>
public class AppUser
{
    public int Id { get; set; }
    public string Email { get; set; } = string.Empty;
    public string NormalizedEmail { get; set; } = string.Empty;
    public bool EmailConfirmed { get; set; }
    public string? PasswordHash { get; set; }
    public string? SecurityStamp { get; set; }
    public string ConcurrencyStamp { get; set; } = Guid.NewGuid().ToString();
    public bool LockoutEnabled { get; set; } = true;
    public DateTimeOffset? LockoutEnd { get; set; }
    public int AccessFailedCount { get; set; }
    public DateTime CreatedAt { get; set; }
}
