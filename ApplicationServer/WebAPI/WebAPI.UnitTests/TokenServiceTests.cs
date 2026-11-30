using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using WebAPI.Auth;
using WebAPI.Models;

namespace WebAPI.UnitTests;

public class TokenServiceTests
{
    private const string Key = "unit-tests-only-signing-key-0123456789";
    private static readonly DateTimeOffset Now = new(2026, 11, 30, 12, 0, 0, 500, TimeSpan.Zero);

    private static TokenService Create(int lifetimeMinutes = 60) =>
        new(Options.Create(new JwtOptions { SigningKey = Key, LifetimeMinutes = lifetimeMinutes }), new FixedTime(Now));

    [Fact]
    public async Task Create_IssuesSignedToken_WithUserAndSessionClaims()
    {
        var user = new AppUser { Id = Guid.NewGuid(), Email = "a@example.com" };
        var sessionId = Guid.NewGuid();

        var (token, expiresAt) = Create().Create(user, sessionId);

        var result = await new JsonWebTokenHandler().ValidateTokenAsync(token, new TokenValidationParameters
        {
            ValidIssuer = JwtOptions.Issuer,
            ValidAudience = JwtOptions.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(Key)),
            ValidateLifetime = false, // the fixed clock is in the past
        });
        Assert.True(result.IsValid, result.Exception?.Message);

        var jwt = (JsonWebToken)result.SecurityToken;
        Assert.Equal(SecurityAlgorithms.HmacSha256, jwt.Alg);
        Assert.Equal(user.Id.ToString(), jwt.Subject);
        Assert.Equal("a@example.com", jwt.GetClaim("email").Value);
        Assert.Equal(sessionId.ToString(), jwt.GetClaim("sid").Value);
        Assert.Equal(Now.AddHours(1).ToUnixTimeSeconds(), expiresAt.ToUnixTimeSeconds());
        // The session row stores expiresAt, so it must be exactly the token's exp (whole seconds).
        Assert.Equal(expiresAt.UtcDateTime, jwt.ValidTo);
    }

    [Fact]
    public void Create_UsesConfiguredLifetime()
    {
        var (_, expiresAt) = Create(lifetimeMinutes: 1).Create(new AppUser { Email = "a@example.com" }, Guid.NewGuid());

        Assert.Equal(Now.AddMinutes(1).ToUnixTimeSeconds(), expiresAt.ToUnixTimeSeconds());
    }

    private sealed class FixedTime(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }
}
