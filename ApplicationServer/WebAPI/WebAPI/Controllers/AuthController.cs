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
    public async Task<IActionResult> Token(Credentials request, CancellationToken ct)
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

        var session = new UserSession { Id = Guid.NewGuid(), UserId = user.Id, SignedInAt = time.GetUtcNow() };
        var (accessToken, expiresAt) = tokens.Create(user, session.Id);
        session.ExpiresAt = expiresAt;
        db.UserSessions.Add(session);
        await db.SaveChangesAsync(ct);

        return Ok(new TokenResponse(accessToken, expiresAt));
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
}

public record Credentials([EmailAddress, MaxLength(256)] string Email, string Password);

public record TokenResponse(string AccessToken, DateTimeOffset ExpiresAt);
