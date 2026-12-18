using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal.Controllers;

[ApiController]
[Route("api")]
public class AuthController(IApiClient api, ILogger<AuthController> logger) : ControllerBase
{
    public const string CsrfClaim = "csrf";

    [HttpPost("auth/sign-up")]
    public async Task<IActionResult> SignUp(Credentials request, CancellationToken ct)
    {
        try
        {
            if (await api.RegisterAsync(request.Email, request.Password, ct) is { } problem)
                return new ObjectResult(problem) { StatusCode = problem.Status };
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
        return await SignIn(request, ct);
    }

    [HttpPost("auth/sign-in")]
    public async Task<IActionResult> SignIn(Credentials request, CancellationToken ct)
    {
        TokenResult? token;
        try
        {
            token = await api.GetTokenAsync(request.Email, request.Password, ct);
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
        if (token is null)
            return Problem(title: "Email or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized);
        if (token is not { Status: "ok", AccessToken: { } accessToken, ExpiresAt: { } expiresAt })
            return Ok(new { mfaRequired = true }); // I9b adds the ha_mfa cookie and the verify step

        // The JWT and a per-session CSRF token live only inside the encrypted cookie.
        var csrf = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var identity = new ClaimsIdentity(
            [new(ClaimTypes.Email, request.Email), new(CsrfClaim, csrf)], CookieAuthenticationDefaults.AuthenticationScheme);
        var props = new AuthenticationProperties { ExpiresUtc = expiresAt, IsPersistent = true };
        props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = accessToken }]);
        await HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), props);
        return NoContent();
    }

    [Authorize]
    [HttpPost("auth/sign-out")]
    public async Task<IActionResult> EndSession()
    {
        try
        {
            if (await HttpContext.GetTokenAsync("access_token") is { } accessToken)
                await api.SignOutAsync(accessToken, CancellationToken.None); // finish even if the caller hangs up
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            logger.LogWarning(ex, "WebAPI sign-out failed; clearing the cookie anyway.");
        }
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me() =>
        Ok(new MeResponse(User.FindFirstValue(ClaimTypes.Email)!, User.FindFirstValue(CsrfClaim)!));

    private ObjectResult Unavailable(HttpRequestException ex)
    {
        logger.LogWarning(ex, "WebAPI auth request failed");
        return Problem(title: "The sign-in service is unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }
}

public record Credentials([EmailAddress, MaxLength(256)] string Email, [MaxLength(256)] string Password);

public record MeResponse(string Email, string CsrfToken);
