using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using WebAPI.Auth;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

public class MeTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (string Sub, string Sid) ClaimsOf(string token)
    {
        var jwt = new JsonWebTokenHandler().ReadJsonWebToken(token);
        return (jwt.GetClaim("sub").Value, jwt.GetClaim("sid").Value);
    }

    private static string Mint(string sub, string sid, string key = PostgresFixture.SigningKey,
                               string audience = JwtOptions.Audience, DateTime? expires = null)
    {
        var now = DateTime.UtcNow;
        return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = JwtOptions.Issuer,
            Audience = audience,
            Claims = new Dictionary<string, object> { ["sub"] = sub, ["sid"] = sid },
            IssuedAt = now.AddHours(-2),
            NotBefore = now.AddHours(-2),
            Expires = expires ?? now.AddHours(1),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256),
        });
    }

    private async Task<HttpStatusCode> Get(string path, string? token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (token is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await fixture.CreateClient().SendAsync(request, Ct)).StatusCode;
    }

    [Fact]
    public async Task Me_ReturnsSignedInUser()
    {
        var (client, email, token) = await fixture.CreateSignedInClient();

        var me = await client.GetFromJsonAsync<JsonElement>("/me", Ct);

        Assert.Equal(email, me.GetProperty("email").GetString());
        Assert.Equal(ClaimsOf(token).Sub, me.GetProperty("id").GetString());
    }

    [Theory]
    [InlineData("valid", HttpStatusCode.OK)]
    [InlineData("none", HttpStatusCode.Unauthorized)]
    [InlineData("expired", HttpStatusCode.Unauthorized)] // 1 minute past exp: beyond the 30 s skew
    [InlineData("wrong key", HttpStatusCode.Unauthorized)]
    [InlineData("wrong audience", HttpStatusCode.Unauthorized)]
    public async Task ProtectedEndpoints_CheckTheToken(string kind, HttpStatusCode expected)
    {
        var (_, _, issued) = await fixture.CreateSignedInClient();
        var (sub, sid) = ClaimsOf(issued);
        var token = kind switch
        {
            "valid" => Mint(sub, sid),
            "none" => null,
            "expired" => Mint(sub, sid, expires: DateTime.UtcNow.AddMinutes(-1)),
            "wrong key" => Mint(sub, sid, key: "some-other-signing-key-0123456789-abcdef"),
            "wrong audience" => Mint(sub, sid, audience: "someone-else"),
            _ => throw new ArgumentOutOfRangeException(nameof(kind)),
        };

        Assert.Equal(expected, await Get("/me", token));
        Assert.Equal(expected, await Get("/bills", token));
    }

    [Fact]
    public async Task SignOut_EndsTheSession_Immediately()
    {
        var (client, _, token) = await fixture.CreateSignedInClient();
        var sid = Guid.Parse(ClaimsOf(token).Sid);

        var response = await client.PostAsync("/auth/sign-out", null, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/me", token));
        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/bills", token));

        using var scope = fixture.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var signedOutAt = (await db.UserSessions.SingleAsync(s => s.Id == sid, Ct)).SignedOutAt;
        Assert.NotNull(signedOutAt);

        // Twice is harmless: the dead token is refused and the row is left as it was.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync("/auth/sign-out", null, Ct)).StatusCode);
        db.ChangeTracker.Clear();
        Assert.Equal(signedOutAt, (await db.UserSessions.SingleAsync(s => s.Id == sid, Ct)).SignedOutAt);
    }

    [Fact]
    public async Task Token_WithAnotherUsersSession_Returns401()
    {
        var (_, _, mine) = await fixture.CreateSignedInClient();
        var (_, _, theirs) = await fixture.CreateSignedInClient();

        var forged = Mint(ClaimsOf(mine).Sub, ClaimsOf(theirs).Sid);

        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/me", forged));
    }

    [Fact]
    public async Task Token_WithUnknownSession_Returns401()
    {
        var (_, _, issued) = await fixture.CreateSignedInClient();

        Assert.Equal(HttpStatusCode.Unauthorized, await Get("/me", Mint(ClaimsOf(issued).Sub, Guid.NewGuid().ToString())));
    }
}
