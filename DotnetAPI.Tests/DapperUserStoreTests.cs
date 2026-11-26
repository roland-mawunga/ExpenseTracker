using Dapper;
using DotnetAPI.Models;
using DotnetAPI.Repositories;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace DotnetAPI.Tests;

/// <summary>The Dapper user store, driven through Identity's real UserManager on a throwaway database.</summary>
public class DapperUserStoreTests : IDisposable
{
    private const string Password = "Correct-Horse-1";

    private readonly TestDatabase _db = new();
    private readonly ServiceProvider _services;
    private readonly IServiceScope _scope;
    private readonly UserManager<AppUser> _users;

    public DapperUserStoreTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton(_db.Settings);
        services.AddIdentityCore<AppUser>(o => o.User.RequireUniqueEmail = true)
                .AddUserStore<DapperUserStore>();
        _services = services.BuildServiceProvider();
        _scope = _services.CreateScope();
        _users = _scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _services.Dispose();
        _db.Dispose();
    }

    private async Task<AppUser> RegisterAsync(string email = "alice@example.test")
    {
        var user = new AppUser { Email = email };
        var result = await _users.CreateAsync(user, Password);
        Assert.True(result.Succeeded, string.Join("; ", result.Errors.Select(e => e.Description)));
        return user;
    }

    // A fresh copy from the database, so assertions check what was saved, not what's in memory.
    private async Task<AppUser> ReloadAsync(AppUser user) => (await _users.FindByIdAsync(user.Id.ToString()))!;

    [Fact]
    public async Task Create_StoresAHash_NeverThePassword()
    {
        var user = await RegisterAsync();

        using var c = _db.Open();
        var stored = c.ExecuteScalar<string>("SELECT PasswordHash FROM Users WHERE Id = @Id", new { user.Id })!;
        Assert.True(user.Id > 0);
        Assert.DoesNotContain(Password, stored);
        Assert.StartsWith("AQAAAA", stored);   // Identity's hash format (base64)
    }

    [Fact]
    public async Task FindByEmail_IgnoresCase_AndKeepsTheEmailAsTyped()
    {
        var user = await RegisterAsync("Alice@Example.test");

        var found = await _users.FindByEmailAsync("ALICE@example.TEST");

        Assert.NotNull(found);
        Assert.Equal(user.Id, found.Id);
        Assert.Equal("Alice@Example.test", found.Email);
    }

    [Fact]
    public async Task CheckPassword_AcceptsOnlyTheRightPassword()
    {
        var user = await ReloadAsync(await RegisterAsync());

        Assert.True(await _users.CheckPasswordAsync(user, Password));
        Assert.False(await _users.CheckPasswordAsync(user, "Wrong-Password-1"));
    }

    [Fact]
    public async Task Register_SameEmailDifferentCase_Fails()
    {
        await RegisterAsync("bob@example.test");

        var result = await _users.CreateAsync(new AppUser { Email = "BOB@example.test" }, Password);

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code == nameof(IdentityErrorDescriber.DuplicateEmail));
    }

    [Fact]
    public async Task SavingAnOutOfDateCopy_FailsInsteadOfOverwriting()
    {
        var created = await RegisterAsync();
        var first = await ReloadAsync(created);
        var second = await ReloadAsync(created);

        Assert.True((await _users.SetLockoutEnabledAsync(first, false)).Succeeded);
        var result = await _users.SetLockoutEnabledAsync(second, true);   // second is now out of date

        Assert.False(result.Succeeded);
        Assert.Contains(result.Errors, e => e.Code == nameof(IdentityErrorDescriber.ConcurrencyFailure));
    }

    [Fact]
    public async Task RepeatedFailedLogins_LockTheAccount_AndTheLockIsSaved()
    {
        var user = await ReloadAsync(await RegisterAsync());

        for (var i = 0; i < 5; i++)   // Identity's default limit
            await _users.AccessFailedAsync(user);

        var saved = await ReloadAsync(user);
        Assert.True(await _users.IsLockedOutAsync(saved));
        Assert.True(saved.LockoutEnd > DateTimeOffset.UtcNow);
        Assert.Equal(0, saved.AccessFailedCount);   // the counter resets once the lockout starts
    }

    [Fact]
    public async Task ChangingThePassword_ChangesTheSecurityStamp()
    {
        var user = await ReloadAsync(await RegisterAsync());
        var stampBefore = user.SecurityStamp;

        Assert.True((await _users.ChangePasswordAsync(user, Password, "New-Password-2")).Succeeded);

        var saved = await ReloadAsync(user);
        Assert.NotEqual(stampBefore, saved.SecurityStamp);   // old login cookies stop working
        Assert.True(await _users.CheckPasswordAsync(saved, "New-Password-2"));
        Assert.False(await _users.CheckPasswordAsync(saved, Password));
    }
}
