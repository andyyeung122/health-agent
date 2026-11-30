using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebAPI.Data;
using WebAPI.Models;

namespace WebAPI.IntegrationTests;

public class UserStoreTests(PostgresFixture fixture)
{
    private const string Password = "correct horse battery";

    [Fact]
    public async Task CreatedUsers_AreStoredWithSaltedHashes_NeverThePlainPassword()
    {
        using var scope = fixture.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var ct = TestContext.Current.CancellationToken;
        await using var tx = await db.Database.BeginTransactionAsync(ct); // rolled back on dispose

        Assert.True((await users.CreateAsync(new AppUser { UserName = "a@example.com", Email = "a@example.com" }, Password)).Succeeded);
        Assert.True((await users.CreateAsync(new AppUser { UserName = "b@example.com", Email = "b@example.com" }, Password)).Succeeded);

        var hashes = await db.Database
            .SqlQuery<string>($"SELECT password_hash AS \"Value\" FROM asp_net_users WHERE email IN ('a@example.com', 'b@example.com')")
            .ToListAsync(ct);

        Assert.Equal(2, hashes.Count);
        Assert.All(hashes, h => Assert.DoesNotContain(Password, h));
        Assert.NotEqual(hashes[0], hashes[1]); // same password, different salt
        Assert.All(hashes, h => Assert.Equal(0x01, Convert.FromBase64String(h)[0])); // IdentityV3 (PBKDF2) format marker
    }

    [Theory]
    [InlineData("elevenchars", false)]   // 11 characters
    [InlineData("twelvechars!", true)]   // 12, no digit or uppercase needed
    [InlineData("alllowercaseletters", true)]
    public async Task PasswordPolicy_IsLengthBased(string password, bool accepted)
    {
        using var scope = fixture.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await using var tx = await db.Database.BeginTransactionAsync(TestContext.Current.CancellationToken);

        var result = await users.CreateAsync(new AppUser { UserName = "p@example.com", Email = "p@example.com" }, password);

        Assert.Equal(accepted, result.Succeeded);
    }
}
