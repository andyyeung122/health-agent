using System.Security.Claims;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using WebAPI.Models;

namespace WebAPI.Auth;

public class JwtOptions
{
    public const string Issuer = "health-agent-api";
    public const string Audience = "health-agent-api";

    public string SigningKey { get; set; } = "";
    public int LifetimeMinutes { get; set; } = 60;
}

public class TokenService(IOptions<JwtOptions> options, TimeProvider time)
{
    private readonly JsonWebTokenHandler _handler = new();

    public (string Token, DateTimeOffset ExpiresAt) Create(AppUser user, Guid sessionId)
    {
        var now = time.GetUtcNow();
        // JWT exp has whole-second precision; truncate so the session row stores the exact same instant.
        var expiresAt = DateTimeOffset.FromUnixTimeSeconds(now.AddMinutes(options.Value.LifetimeMinutes).ToUnixTimeSeconds());

        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = JwtOptions.Issuer,
            Audience = JwtOptions.Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
                new Claim(JwtRegisteredClaimNames.Email, user.Email!),
                new Claim(JwtRegisteredClaimNames.Sid, sessionId.ToString()),
            ]),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Encoding.UTF8.GetBytes(options.Value.SigningKey)), SecurityAlgorithms.HmacSha256),
        });
        return (token, expiresAt);
    }
}
