using System.Buffers.Text;
using System.ComponentModel.DataAnnotations;
using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;

namespace HealthPortal.Controllers;

[ApiController]
[Route("api")]
public class AuthController(
    IApiClient api, IDataProtectionProvider protection, IOptionsMonitor<CookieAuthenticationOptions> cookieOptions,
    ILogger<AuthController> logger) : ControllerBase
{
    public const string CsrfClaim = "csrf";
    public const string MfaCookie = "ha_mfa";
    public const string DeviceCookie = "ha_device";
    private static readonly TimeSpan MfaLifetime = TimeSpan.FromMinutes(10);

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
            token = await api.GetTokenAsync(request.Email, request.Password, ReadCookie(DeviceCookie), ct);
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
        if (token is null)
            return Problem(title: "Email or password is incorrect.", statusCode: StatusCodes.Status401Unauthorized);

        if (token is { Status: "ok", AccessToken: { } accessToken, ExpiresAt: { } expiresAt })
        {
            await StartSession(request.Email, accessToken, expiresAt);
            return NoContent();
        }

        // A code was emailed: remember which challenge (and whose) in a short-lived encrypted cookie.
        var pending = JsonSerializer.Serialize(new MfaPending(token.ChallengeId!.Value, request.Email));
        WriteCookie(MfaCookie, pending, DateTimeOffset.UtcNow + MfaLifetime);
        return Ok(new { mfaRequired = true });
    }

    [HttpPost("auth/mfa/verify")]
    public async Task<IActionResult> VerifyMfa(MfaCodeRequest request, CancellationToken ct)
    {
        if (ReadPending() is not { } pending)
            return WrongCode();
        MfaResult? result;
        try
        {
            result = await api.VerifyMfaAsync(pending.ChallengeId, request.Code, request.TrustDevice, ct);
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
        if (result is null)
            return WrongCode(); // ha_mfa stays, so the user can try again until WebAPI kills the challenge

        await StartSession(pending.Email, result.AccessToken, result.ExpiresAt);
        if (result is { DeviceToken: { } deviceToken, DeviceExpiresAt: { } deviceExpiresAt })
            WriteCookie(DeviceCookie, deviceToken, deviceExpiresAt);
        Response.Cookies.Delete(MfaCookie, CookieOptions());
        return NoContent();
    }

    [HttpPost("auth/mfa/resend")]
    public async Task<IActionResult> ResendMfa(CancellationToken ct)
    {
        if (ReadPending() is not { } pending)
            return WrongCode();
        HttpStatusCode status;
        try
        {
            status = await api.ResendMfaAsync(pending.ChallengeId, ct);
        }
        catch (HttpRequestException ex)
        {
            return Unavailable(ex);
        }
        return status switch
        {
            HttpStatusCode.NoContent => NoContent(),
            HttpStatusCode.TooManyRequests => Problem(title: "Please wait before asking for another code.", statusCode: StatusCodes.Status429TooManyRequests),
            HttpStatusCode.Unauthorized => WrongCode(),
            HttpStatusCode.ServiceUnavailable => CodeNotSent(),
            _ => Problem(title: "The sign-in service is unavailable.", statusCode: StatusCodes.Status502BadGateway),
        };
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
        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme); // ha_device stays: the browser is still trusted
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me() =>
        Ok(new MeResponse(User.FindFirstValue(ClaimTypes.Email)!, User.FindFirstValue(CsrfClaim)!));

    // The JWT and a per-session CSRF token live only inside the encrypted cookie.
    private Task StartSession(string email, string accessToken, DateTimeOffset expiresAt)
    {
        var csrf = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var identity = new ClaimsIdentity(
            [new(ClaimTypes.Email, email), new(CsrfClaim, csrf)], CookieAuthenticationDefaults.AuthenticationScheme);
        var props = new AuthenticationProperties { ExpiresUtc = expiresAt, IsPersistent = true };
        props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = accessToken }]);
        return HttpContext.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity), props);
    }

    // Same HttpOnly / SameSite / Secure rules as ha_session, so the three cookies can't drift apart.
    private CookieOptions CookieOptions() =>
        cookieOptions.Get(CookieAuthenticationDefaults.AuthenticationScheme).Cookie.Build(HttpContext);

    private void WriteCookie(string name, string value, DateTimeOffset expires)
    {
        var options = CookieOptions();
        options.Expires = expires;
        var protector = protection.CreateProtector(name).ToTimeLimitedDataProtector();
        Response.Cookies.Append(name, protector.Protect(value, expires), options);
    }

    // null when missing, tampered with or past its lifetime.
    private string? ReadCookie(string name)
    {
        if (Request.Cookies[name] is not { } value)
            return null;
        try
        {
            return protection.CreateProtector(name).ToTimeLimitedDataProtector().Unprotect(value);
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private MfaPending? ReadPending() =>
        ReadCookie(MfaCookie) is { } json ? JsonSerializer.Deserialize<MfaPending>(json) : null;

    private ObjectResult WrongCode() =>
        Problem(title: "That code is incorrect or has expired.", statusCode: StatusCodes.Status401Unauthorized);

    private ObjectResult CodeNotSent() =>
        Problem(title: "We couldn't email your sign-in code. Try again in a minute.", statusCode: StatusCodes.Status503ServiceUnavailable);

    private ObjectResult Unavailable(HttpRequestException ex)
    {
        logger.LogWarning(ex, "WebAPI auth request failed");
        return ex.StatusCode == HttpStatusCode.ServiceUnavailable
            ? CodeNotSent()
            : Problem(title: "The sign-in service is unavailable.", statusCode: StatusCodes.Status502BadGateway);
    }

    private record MfaPending(Guid ChallengeId, string Email);
}

public record Credentials([EmailAddress, MaxLength(256)] string Email, [MaxLength(256)] string Password);

public record MfaCodeRequest([MaxLength(32)] string Code, bool TrustDevice);

public record MeResponse(string Email, string CsrfToken);
