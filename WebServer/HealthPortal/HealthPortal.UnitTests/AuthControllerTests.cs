using System.Security.Claims;
using HealthPortal.Controllers;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace HealthPortal.UnitTests;

public class AuthControllerTests
{
    private const string Email = "new.user@example.com";
    private const string Password = "correct horse battery";
    private static readonly DateTimeOffset ExpiresAt = new(2026, 12, 18, 13, 0, 0, TimeSpan.Zero);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly Mock<IApiClient> _api = new();
    private readonly Mock<IAuthenticationService> _auth = new();
    private readonly List<(ClaimsPrincipal User, AuthenticationProperties Props)> _signIns = [];

    public AuthControllerTests() =>
        _auth.Setup(a => a.SignInAsync(It.IsAny<HttpContext>(), It.IsAny<string>(), It.IsAny<ClaimsPrincipal>(), It.IsAny<AuthenticationProperties>()))
            .Callback<HttpContext, string, ClaimsPrincipal, AuthenticationProperties>((_, _, user, props) => _signIns.Add((user, props)))
            .Returns(Task.CompletedTask);

    private AuthController CreateController(ClaimsPrincipal? user = null)
    {
        var services = new ServiceCollection().AddLogging();
        services.AddControllers(); // ProblemDetailsFactory, used by Problem()
        services.AddAuthentication().AddCookie(); // cookie options + Data Protection, as in Program.cs
        services.AddSingleton(_auth.Object);      // registered last, so it replaces the real sign-in service
        var provider = services.BuildServiceProvider();
        return new(_api.Object, provider.GetRequiredService<IDataProtectionProvider>(),
            provider.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>(), NullLogger<AuthController>.Instance)
        {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                RequestServices = provider,
                User = user ?? new ClaimsPrincipal(),
            },
        },
        };
    }

    private void TokenIs(TokenResult? result) =>
        _api.Setup(a => a.GetTokenAsync(Email, Password, null, It.IsAny<CancellationToken>())).ReturnsAsync(result);

    private static int? StatusOf(IActionResult result) => Assert.IsAssignableFrom<IStatusCodeActionResult>(result).StatusCode;

    [Fact]
    public async Task SignIn_Success_StoresTheToken_AndExpiresWithIt()
    {
        TokenIs(new TokenResult("ok", "jwt-value", ExpiresAt, null));

        var result = await CreateController().SignIn(new Credentials(Email, Password), Ct);

        Assert.Equal(StatusCodes.Status204NoContent, StatusOf(result));
        var (user, props) = Assert.Single(_signIns);
        Assert.Equal("jwt-value", props.GetTokenValue("access_token"));
        Assert.Equal(ExpiresAt, props.ExpiresUtc);
        Assert.True(props.IsPersistent);
        Assert.Equal(Email, user.FindFirstValue(ClaimTypes.Email));
        Assert.False(string.IsNullOrEmpty(user.FindFirstValue(AuthController.CsrfClaim)));
    }

    [Fact]
    public async Task SignIn_EachSessionGetsItsOwnCsrfToken()
    {
        TokenIs(new TokenResult("ok", "jwt-value", ExpiresAt, null));

        await CreateController().SignIn(new Credentials(Email, Password), Ct);
        await CreateController().SignIn(new Credentials(Email, Password), Ct);

        Assert.Equal(2, _signIns.Select(s => s.User.FindFirstValue(AuthController.CsrfClaim)).Distinct().Count());
    }

    [Fact]
    public async Task SignIn_WebApi401_ReturnsGeneric401_AndNoCookie()
    {
        TokenIs(null);

        var result = await CreateController().SignIn(new Credentials(Email, Password), Ct);

        Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(result));
        Assert.Equal("Email or password is incorrect.", Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(result).Value).Title);
        Assert.Empty(_signIns);
    }

    [Fact]
    public async Task SignIn_MfaRequired_SetsOnlyTheEncryptedMfaCookie()
    {
        var challengeId = Guid.NewGuid();
        TokenIs(new TokenResult("mfa_required", null, null, challengeId));
        var controller = CreateController();

        var result = await controller.SignIn(new Credentials(Email, Password), Ct);

        Assert.Equal(StatusCodes.Status200OK, StatusOf(result));
        Assert.Empty(_signIns);
        var cookie = Assert.Single(controller.Response.Headers.SetCookie.ToArray())!;
        Assert.StartsWith("ha_mfa=", cookie);
        Assert.Contains("httponly", cookie);
        Assert.DoesNotContain(challengeId.ToString(), cookie);
        Assert.DoesNotContain(Email, Uri.UnescapeDataString(cookie));
    }

    [Fact]
    public async Task SignIn_CodeEmailFails_Returns503()
    {
        _api.Setup(a => a.GetTokenAsync(Email, Password, null, It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("503", null, System.Net.HttpStatusCode.ServiceUnavailable));

        Assert.Equal(StatusCodes.Status503ServiceUnavailable, StatusOf(await CreateController().SignIn(new Credentials(Email, Password), Ct)));
    }

    [Fact]
    public async Task VerifyMfa_WithoutTheMfaCookie_Returns401_WithoutCallingWebApi()
    {
        var result = await CreateController().VerifyMfa(new MfaCodeRequest("AB3D5FGH", true), Ct);

        Assert.Equal(StatusCodes.Status401Unauthorized, StatusOf(result));
        _api.Verify(a => a.VerifyMfaAsync(It.IsAny<Guid>(), It.IsAny<string>(), It.IsAny<bool>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SignIn_WebApiDown_Returns502()
    {
        _api.Setup(a => a.GetTokenAsync(Email, Password, null, It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("refused"));

        Assert.Equal(StatusCodes.Status502BadGateway, StatusOf(await CreateController().SignIn(new Credentials(Email, Password), Ct)));
    }

    [Fact]
    public async Task SignUp_Conflict_PassesThrough_AndDoesNotSignIn()
    {
        _api.Setup(a => a.RegisterAsync(Email, Password, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ProblemDetails { Status = 409, Title = "An account with this email already exists." });

        var result = await CreateController().SignUp(new Credentials(Email, Password), Ct);

        Assert.Equal(StatusCodes.Status409Conflict, StatusOf(result));
        Assert.Equal("An account with this email already exists.", Assert.IsType<ProblemDetails>(Assert.IsType<ObjectResult>(result).Value).Title);
        _api.Verify(a => a.GetTokenAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task SignUp_Success_ThenSignsIn()
    {
        _api.Setup(a => a.RegisterAsync(Email, Password, It.IsAny<CancellationToken>())).ReturnsAsync((ProblemDetails?)null);
        TokenIs(new TokenResult("ok", "jwt-value", ExpiresAt, null));

        var result = await CreateController().SignUp(new Credentials(Email, Password), Ct);

        Assert.Equal(StatusCodes.Status204NoContent, StatusOf(result));
        Assert.Single(_signIns);
    }

    private void SessionHasToken(string token)
    {
        var props = new AuthenticationProperties();
        props.StoreTokens([new AuthenticationToken { Name = "access_token", Value = token }]);
        _auth.Setup(a => a.AuthenticateAsync(It.IsAny<HttpContext>(), It.IsAny<string?>()))
            .ReturnsAsync(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(), props, "Cookies")));
    }

    [Fact]
    public async Task SignOut_EndsTheWebApiSession_WithTheStoredToken_AndClearsTheCookie()
    {
        SessionHasToken("jwt-value");

        var result = await CreateController().EndSession();

        Assert.Equal(StatusCodes.Status204NoContent, StatusOf(result));
        _api.Verify(a => a.SignOutAsync("jwt-value", It.IsAny<CancellationToken>()), Times.Once);
        _auth.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Fact]
    public async Task SignOut_WebApiFails_StillClearsTheCookie()
    {
        SessionHasToken("jwt-value");
        _api.Setup(a => a.SignOutAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).ThrowsAsync(new HttpRequestException("down"));

        var result = await CreateController().EndSession();

        Assert.Equal(StatusCodes.Status204NoContent, StatusOf(result));
        _auth.Verify(a => a.SignOutAsync(It.IsAny<HttpContext>(), It.IsAny<string?>(), It.IsAny<AuthenticationProperties?>()), Times.Once);
    }

    [Fact]
    public void Me_ReturnsEmailAndTheSessionsCsrfToken()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new(ClaimTypes.Email, Email), new(AuthController.CsrfClaim, "csrf-value")], "Cookies"));

        var me = Assert.IsType<MeResponse>(Assert.IsType<OkObjectResult>(CreateController(user).Me()).Value);

        Assert.Equal(new MeResponse(Email, "csrf-value"), me);
    }
}
