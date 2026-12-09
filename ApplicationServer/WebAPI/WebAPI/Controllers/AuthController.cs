using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Mvc;
using WebAPI.Auth;
using WebAPI.Data;
using WebAPI.Models;

namespace WebAPI.Controllers;

[ApiController]
[Route("auth")]
public class AuthController(
    UserManager<AppUser> users, TokenService tokens, AppDbContext db, TimeProvider time,
    IEmailClient email, ILogger<AuthController> logger) : ControllerBase
{
    [HttpPost("register")]
    public async Task<IActionResult> Register(Credentials request, CancellationToken ct)
    {
        // Plain password in; Identity validates it, salts + hashes it, and inserts the user.
        var result = await users.CreateAsync(new AppUser { UserName = request.Email, Email = request.Email }, request.Password);
        if (result.Succeeded)
        {
            await TrySendWelcome(request.Email, ct);
            return StatusCode(StatusCodes.Status201Created);
        }

        if (result.Errors.Any(e => e.Code is "DuplicateEmail" or "DuplicateUserName"))
            return Problem(title: "An account with this email already exists.", statusCode: StatusCodes.Status409Conflict);

        foreach (var error in result.Errors)
            ModelState.AddModelError(error.Code, error.Description);
        return ValidationProblem(ModelState);
    }

    [HttpPost("token")]
    public async Task<IActionResult> Token(SignInRequest request, CancellationToken ct)
    {
        var user = await users.FindByEmailAsync(request.Email);
        if (user is null || await users.IsLockedOutAsync(user))
            return InvalidCredentials();

        if (!await users.CheckPasswordAsync(user, request.Password))
        {
            await users.AccessFailedAsync(user); // the 5th failure locks the account for 5 minutes
            return InvalidCredentials();
        }
        await users.ResetAccessFailedCountAsync(user);

        var now = time.GetUtcNow();
        if (request.DeviceToken is { } deviceToken)
        {
            var hash = Mfa.HashDeviceToken(deviceToken);
            var trusted = await db.TrustedDevices
                .Where(d => d.UserId == user.Id && d.TokenHash == hash && d.ExpiresAt > now)
                .ExecuteUpdateAsync(u => u.SetProperty(d => d.LastUsedAt, now), ct);
            if (trusted > 0)
            {
                var (accessToken, expiresAt) = await StartSession(user, ct);
                return Ok(new SignedIn("ok", accessToken, expiresAt));
            }
        }

        // Untrusted browser: email a code. The challenge is saved only once the email is on its way.
        var code = Mfa.NewCode();
        if (!await TrySendCode(user, code, ct))
            return CodeNotSent();
        var challenge = new MfaChallenge
        {
            Id = Guid.NewGuid(), UserId = user.Id, CodeHash = users.PasswordHasher.HashPassword(user, code),
            CreatedAt = now, ExpiresAt = now + Mfa.CodeLifetime, CodesSent = 1, LastSentAt = now,
        };
        db.MfaChallenges.Add(challenge);
        await db.SaveChangesAsync(ct);
        return Ok(new MfaRequired("mfa_required", challenge.Id));
    }

    [HttpPost("mfa/verify")]
    public async Task<IActionResult> VerifyMfa(MfaVerifyRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        // Claim an attempt atomically before checking, so parallel guesses can't exceed the limit.
        var claimed = await LiveChallenge(request.ChallengeId, now)
            .ExecuteUpdateAsync(u => u.SetProperty(c => c.FailedAttempts, c => c.FailedAttempts + 1), ct);
        if (claimed == 0)
            return WrongCode();

        var challenge = await db.MfaChallenges.AsNoTracking().SingleAsync(c => c.Id == request.ChallengeId, ct);
        var user = (await users.FindByIdAsync(challenge.UserId.ToString()))!;
        var matches = users.PasswordHasher.VerifyHashedPassword(user, challenge.CodeHash, Mfa.Normalize(request.Code))
            != PasswordVerificationResult.Failed;
        // Right code: give the claimed attempt back and close the challenge (only one request can win).
        if (!matches || await db.MfaChallenges.Where(c => c.Id == challenge.Id && c.CompletedAt == null)
                .ExecuteUpdateAsync(u => u
                    .SetProperty(c => c.CompletedAt, now)
                    .SetProperty(c => c.FailedAttempts, c => c.FailedAttempts - 1), ct) == 0)
            return WrongCode();

        string? deviceToken = null;
        DateTimeOffset? deviceExpiresAt = null;
        if (request.TrustDevice)
        {
            deviceToken = Mfa.NewDeviceToken();
            deviceExpiresAt = now + Mfa.DeviceLifetime;
            db.TrustedDevices.Add(new TrustedDevice
            {
                Id = Guid.NewGuid(), UserId = user.Id, TokenHash = Mfa.HashDeviceToken(deviceToken),
                CreatedAt = now, ExpiresAt = deviceExpiresAt.Value, LastUsedAt = now,
            });
        }
        var (accessToken, expiresAt) = await StartSession(user, ct); // saves the device row too
        return Ok(new MfaVerified(accessToken, expiresAt, deviceToken, deviceExpiresAt));
    }

    [HttpPost("mfa/resend")]
    public async Task<IActionResult> ResendMfa(MfaResendRequest request, CancellationToken ct)
    {
        var now = time.GetUtcNow();
        var challenge = await LiveChallenge(request.ChallengeId, now).SingleOrDefaultAsync(ct);
        if (challenge is null)
            return WrongCode();
        if (now - challenge.LastSentAt < Mfa.ResendCooldown || challenge.CodesSent >= Mfa.MaxCodesSent)
            return Problem(title: "Please wait before asking for another code.", statusCode: StatusCodes.Status429TooManyRequests);

        var user = (await users.FindByIdAsync(challenge.UserId.ToString()))!;
        var code = Mfa.NewCode();
        if (!await TrySendCode(user, code, ct))
            return CodeNotSent();
        challenge.CodeHash = users.PasswordHasher.HashPassword(user, code); // the old code stops working
        challenge.CodesSent++;
        challenge.LastSentAt = now;
        await db.SaveChangesAsync(ct);
        return NoContent();
    }

    [Authorize]
    [HttpPost("sign-out")]
    public async Task<IActionResult> EndSession()
    {
        var sid = Guid.Parse(User.FindFirstValue("sid")!);
        DateTimeOffset? now = time.GetUtcNow();
        // No request CancellationToken: a sign-out must finish even if the caller hangs up.
        await db.UserSessions.Where(s => s.Id == sid && s.SignedOutAt == null)
            .ExecuteUpdateAsync(u => u.SetProperty(s => s.SignedOutAt, now));
        return NoContent();
    }

    private IQueryable<MfaChallenge> LiveChallenge(Guid id, DateTimeOffset now) => db.MfaChallenges.Where(c =>
        c.Id == id && c.CompletedAt == null && c.ExpiresAt > now && c.FailedAttempts < Mfa.MaxFailedAttempts);

    private async Task<(string AccessToken, DateTimeOffset ExpiresAt)> StartSession(AppUser user, CancellationToken ct)
    {
        var session = new UserSession { Id = Guid.NewGuid(), UserId = user.Id, SignedInAt = time.GetUtcNow() };
        var (accessToken, expiresAt) = tokens.Create(user, session.Id);
        session.ExpiresAt = expiresAt;
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(ct);
        return (accessToken, expiresAt);
    }

    private async Task<bool> TrySendCode(AppUser user, string code, CancellationToken ct)
    {
        try
        {
            await email.SendMfaCodeAsync(user.Email!, code, ct);
            return true;
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Sign-in code email was not sent."); // no address, no code
            return false;
        }
    }

    // Best-effort: the account exists either way, so a mail problem must not fail sign-up.
    private async Task TrySendWelcome(string to, CancellationToken ct)
    {
        try
        {
            await email.SendWelcomeAsync(to, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !ct.IsCancellationRequested))
        {
            logger.LogWarning(ex, "Welcome email was not sent; the account was created anyway."); // no address: personal data
        }
    }

    // One answer for unknown email, wrong password and lockout, so none of them can be told apart.
    private ObjectResult InvalidCredentials() =>
        Problem(title: "Email or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized);

    // Same answer for an unknown, finished, expired or exhausted challenge and a wrong code.
    private ObjectResult WrongCode() =>
        Problem(title: "That code is incorrect or has expired.", statusCode: StatusCodes.Status401Unauthorized);

    private ObjectResult CodeNotSent() =>
        Problem(title: "We couldn't email your sign-in code. Try again in a minute.", statusCode: StatusCodes.Status503ServiceUnavailable);
}

public record Credentials([EmailAddress, MaxLength(256)] string Email, string Password);

public record SignInRequest([EmailAddress, MaxLength(256)] string Email, string Password, [MaxLength(100)] string? DeviceToken);

public record SignedIn(string Status, string AccessToken, DateTimeOffset ExpiresAt);

public record MfaRequired(string Status, Guid ChallengeId);

public record MfaVerifyRequest(Guid ChallengeId, [MaxLength(32)] string Code, bool TrustDevice);

public record MfaVerified(string AccessToken, DateTimeOffset ExpiresAt, string? DeviceToken, DateTimeOffset? DeviceExpiresAt);

public record MfaResendRequest(Guid ChallengeId);
