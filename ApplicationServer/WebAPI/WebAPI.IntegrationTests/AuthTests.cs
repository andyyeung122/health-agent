using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

public class AuthTests(PostgresFixture fixture)
{
    private const string Password = "correct horse battery";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private Task<HttpResponseMessage> Register(string email, string password) =>
        fixture.CreateClient().PostAsJsonAsync("/auth/register", new { email, password }, Ct);

    private Task<HttpResponseMessage> Token(string email, string password) =>
        fixture.CreateClient().PostAsJsonAsync("/auth/token", new { email, password }, Ct);

    private async Task<int> SessionCount(string email)
    {
        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await db.UserSessions.CountAsync(s => db.Users.Any(u => u.Id == s.UserId && u.Email == email), Ct);
    }

    [Theory]
    [InlineData("twelvechars!", HttpStatusCode.Created)]
    [InlineData("elevenchars", HttpStatusCode.BadRequest)]
    public async Task Register_EnforcesTwelveCharacterMinimum(string password, HttpStatusCode expected)
    {
        var response = await Register(NewEmail(), password);

        Assert.Equal(expected, response.StatusCode);
    }

    [Fact]
    public async Task Register_DuplicateEmail_InAnyCase_Returns409()
    {
        var email = NewEmail();
        Assert.Equal(HttpStatusCode.Created, (await Register(email, Password)).StatusCode);

        var response = await Register(email.ToUpperInvariant(), Password);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task Token_RightPassword_ReturnsToken_AndRecordsOneSession()
    {
        var email = NewEmail();
        await Register(email, Password);

        var response = await Token(email, Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.False(string.IsNullOrEmpty(json.RootElement.GetProperty("accessToken").GetString()));
        var expiresAt = json.RootElement.GetProperty("expiresAt").GetDateTimeOffset();

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var session = await db.UserSessions.SingleAsync(s => db.Users.Any(u => u.Id == s.UserId && u.Email == email), Ct);
        Assert.Null(session.SignedOutAt);
        Assert.Equal(expiresAt, session.ExpiresAt);
        Assert.InRange(session.SignedInAt, DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow);
    }

    [Fact]
    public async Task Token_WrongPassword_Or_UnknownEmail_Returns401_WithoutSession()
    {
        var email = NewEmail();
        await Register(email, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Token(email, "wrong password 123")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Token(NewEmail(), Password)).StatusCode);
        Assert.Equal(0, await SessionCount(email));
    }

    [Fact]
    public async Task Token_AfterFiveFailures_RightPasswordIsRefused()
    {
        var email = NewEmail();
        await Register(email, Password);
        for (var i = 0; i < 5; i++)
            await Token(email, "wrong password 123");

        var response = await Token(email, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal(0, await SessionCount(email));
    }

    [Fact]
    public void App_RefusesToStart_WithoutSigningKey()
    {
        // Empty overrides any user-secrets value on a developer machine.
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(b => b.UseSetting("Jwt:SigningKey", ""));

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Jwt:SigningKey", ex.ToString());
    }
}
