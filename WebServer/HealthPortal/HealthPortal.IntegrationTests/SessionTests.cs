using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using LoggingService;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HealthPortal.IntegrationTests;

// The real BFF pipeline (cookies, filters, ApiClient, BearerTokenHandler) with WebAPI replaced by a stub.
public class SessionTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly StubWebApi _webApi = new();
    private readonly Clock _clock = new();
    private readonly WebApplicationFactory<Program> _app;

    public SessionTests() => _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
        .UseSetting("Api:BaseUrl", "http://webapi.test")
        .UseSetting("Alerts:EmailApiBaseUrl", "") // off: Development config points at localhost:5300
        .ConfigureTestServices(s =>
        {
            s.AddHttpClient<IApiClient, ApiClient>().ConfigurePrimaryHttpMessageHandler(() => _webApi);
            s.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, o => o.TimeProvider = _clock);
        }));

    public void Dispose() => _app.Dispose();

    private async Task<HttpClient> SignedInClient(WebApplicationFactory<Program>? app = null)
    {
        var client = (app ?? _app).CreateClient();
        var response = await client.PostAsJsonAsync("/api/auth/sign-in", new { email = "a@example.com", password = "correct horse battery" }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        return client;
    }

    private static async Task<string> CsrfToken(HttpClient client) =>
        (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("csrfToken").GetString()!;

    private static Task<HttpResponseMessage> SignOut(HttpClient client, string? csrf)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/sign-out");
        if (csrf is not null)
            request.Headers.Add("X-CSRF-Token", csrf);
        return client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Bills_WithoutCookie_Returns401_NotARedirect()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.GetAsync("/api/bills", Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Null(_webApi.BillsAuthorization);
    }

    [Fact]
    public async Task SignIn_SetsAnHttpOnlyLaxCookie_ThatHoldsNoReadableToken()
    {
        var response = await _app.CreateClient().PostAsJsonAsync("/api/auth/sign-in", new { email = "a@example.com", password = "pw" }, Ct);

        var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("ha_session=", cookie);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(StubWebApi.AccessToken, cookie);
    }

    [Fact]
    public async Task Bills_ForwardsTheSessionsToken_ToWebApi()
    {
        var client = await SignedInClient();

        var response = await client.GetAsync("/api/bills", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"Bearer {StubWebApi.AccessToken}", _webApi.BillsAuthorization);
    }

    [Fact]
    public async Task SignIn_Me_SignOut_Me()
    {
        var client = await SignedInClient();
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me", Ct);
        Assert.Equal("a@example.com", me.GetProperty("email").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SignOut(client, me.GetProperty("csrfToken").GetString())).StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Ct)).StatusCode);
        Assert.Equal($"Bearer {StubWebApi.AccessToken}", _webApi.SignOutAuthorization);
    }

    [Fact]
    public async Task ReplayingACookieCopiedBeforeSignOut_Gets401()
    {
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = false });
        var signIn = await SignIn(client);
        var cookie = signIn.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith("ha_session=")).Split(';')[0];
        HttpRequestMessage WithCookie(HttpMethod method, string path)
        {
            var request = new HttpRequestMessage(method, path);
            request.Headers.Add("Cookie", cookie);
            return request;
        }
        var me = await (await client.SendAsync(WithCookie(HttpMethod.Get, "/api/me"), Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var signOut = WithCookie(HttpMethod.Post, "/api/auth/sign-out");
        signOut.Headers.Add("X-CSRF-Token", me.GetProperty("csrfToken").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.SendAsync(signOut, Ct)).StatusCode);

        var replay = await client.SendAsync(WithCookie(HttpMethod.Get, "/api/me"), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
    }

    [Fact]
    public async Task Session_EndsWhenTheTokenExpires()
    {
        _webApi.Lifetime = TimeSpan.FromMinutes(1);
        _webApi.Now = _clock.GetUtcNow;
        var client = await SignedInClient();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me", Ct)).StatusCode);

        _clock.Advance(TimeSpan.FromMinutes(1) + TimeSpan.FromSeconds(1));

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task SignOut_WithoutTheRightCsrfToken_Returns403_AndKeepsTheSession(string? csrf)
    {
        var client = await SignedInClient();

        Assert.Equal(HttpStatusCode.Forbidden, (await SignOut(client, csrf)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/me", Ct)).StatusCode);
        Assert.Null(_webApi.SignOutAuthorization);
    }

    private static string[] CookieNames(HttpResponseMessage response) =>
        response.Headers.TryGetValues("Set-Cookie", out var values) ? [.. values.Select(v => v[..v.IndexOf('=')])] : [];

    private static Task<HttpResponseMessage> SignIn(HttpClient client) =>
        client.PostAsJsonAsync("/api/auth/sign-in", new { email = "a@example.com", password = "correct horse battery" }, Ct);

    private static Task<HttpResponseMessage> Verify(HttpClient client, string code, bool trustDevice = true) =>
        client.PostAsJsonAsync("/api/auth/mfa/verify", new { code, trustDevice }, Ct);

    [Fact]
    public async Task MfaRequired_SignIn_SetsOnlyTheMfaCookie()
    {
        _webApi.RequireMfa = true;
        var client = _app.CreateClient();

        var response = await SignIn(client);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True((await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("mfaRequired").GetBoolean());
        Assert.Equal(["ha_mfa"], CookieNames(response));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/me", Ct)).StatusCode);
    }

    [Fact]
    public async Task Verify_WrongCode_Returns401_AndTheChallengeCanBeRetried()
    {
        _webApi.RequireMfa = true;
        var client = _app.CreateClient();
        await SignIn(client);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(client, "WRONGCDE")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Verify(client, StubWebApi.RightCode)).StatusCode);
    }

    [Fact]
    public async Task Verify_SetsSessionAndDeviceCookies_ClearsMfa_AndTheDeviceThenSkipsMfa()
    {
        _webApi.RequireMfa = true;
        var client = _app.CreateClient();
        await SignIn(client);

        var verified = await Verify(client, StubWebApi.RightCode);

        Assert.Equal(HttpStatusCode.NoContent, verified.StatusCode);
        Assert.Equal(["ha_device", "ha_mfa", "ha_session"], CookieNames(verified).Order());
        Assert.DoesNotContain(verified.Headers.GetValues("Set-Cookie"), c => c.Contains(StubWebApi.DeviceSecret));
        var me = await client.GetFromJsonAsync<JsonElement>("/api/me", Ct);
        Assert.Equal("a@example.com", me.GetProperty("email").GetString());

        Assert.Equal(HttpStatusCode.NoContent, (await SignOut(client, me.GetProperty("csrfToken").GetString())).StatusCode);
        var again = await SignIn(client);
        Assert.Equal(HttpStatusCode.NoContent, again.StatusCode); // trusted: straight to a session
        Assert.Equal(StubWebApi.DeviceSecret, _webApi.LastDeviceToken);
    }

    [Fact]
    public async Task Verify_WithoutTrust_SetsNoDeviceCookie()
    {
        _webApi.RequireMfa = true;
        var client = _app.CreateClient();
        await SignIn(client);

        var verified = await Verify(client, StubWebApi.RightCode, trustDevice: false);

        Assert.Equal(["ha_mfa", "ha_session"], CookieNames(verified).Order());
    }

    [Fact]
    public async Task TwoSessions_GetDifferentCsrfTokens()
    {
        Assert.NotEqual(await CsrfToken(await SignedInClient()), await CsrfToken(await SignedInClient()));
    }

    [Fact]
    public async Task WebApiDown_ReturnsAGeneric500_AndRaisesAnAlert()
    {
        var emailApi = new StubEmailApi();
        using var app = _app.WithWebHostBuilder(b => b
            .UseSetting("Alerts:EmailApiBaseUrl", "http://email.test")
            .ConfigureTestServices(s => s.AddHttpClient(AlertsExtensions.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => emailApi)));
        var client = await SignedInClient(app);
        _webApi.Down = true;

        var response = await client.GetAsync("/api/me", Ct); // the per-request session check can't reach WebAPI

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(StubWebApi.DownMessage, await response.Content.ReadAsStringAsync(Ct));
        var body = await emailApi.FirstAlert.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
        Assert.Equal("HealthPortal", JsonDocument.Parse(body).RootElement.GetProperty("app").GetString());
        Assert.DoesNotContain(StubWebApi.DownMessage, body);
    }

    private sealed class StubEmailApi : HttpMessageHandler
    {
        public TaskCompletionSource<string> FirstAlert { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            FirstAlert.TrySetResult(await request.Content!.ReadAsStringAsync(ct));
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class StubWebApi : HttpMessageHandler
    {
        public const string AccessToken = "stub-jwt-for-tests";
        public const string RightCode = "AB3D5FGH";
        public const string DeviceSecret = "stub-device-secret";
        public static readonly Guid ChallengeId = Guid.NewGuid();
        public const string DownMessage = "connection refused (webapi.test:80)";
        public bool Down { get; set; }
        public bool RequireMfa { get; set; } // like WebAPI for an untrusted browser
        public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(1);
        public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;
        public string? BillsAuthorization { get; private set; }
        public string? SignOutAuthorization { get; private set; }
        public string? LastDeviceToken { get; private set; }
        private bool _signedOut; // like user_sessions.signed_out_at for the one stub session

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (Down) throw new HttpRequestException(DownMessage);
            var auth = request.Headers.Authorization?.ToString();
            var json = request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct)).RootElement;
            var signedIn = new { status = "ok", accessToken = AccessToken, expiresAt = Now() + Lifetime };
            var (status, body) = request.RequestUri!.AbsolutePath switch
            {
                "/auth/token" => TokenAnswer(json.GetProperty("deviceToken").GetString()),
                "/auth/mfa/verify" when json.GetProperty("challengeId").GetGuid() == ChallengeId && json.GetProperty("code").GetString() == RightCode =>
                    (HttpStatusCode.OK, JsonSerializer.Serialize(json.GetProperty("trustDevice").GetBoolean()
                        ? new { accessToken = AccessToken, expiresAt = Now() + Lifetime, deviceToken = (string?)DeviceSecret, deviceExpiresAt = (DateTimeOffset?)Now().AddDays(30) }
                        : new { accessToken = AccessToken, expiresAt = Now() + Lifetime, deviceToken = (string?)null, deviceExpiresAt = (DateTimeOffset?)null })),
                "/auth/mfa/verify" => (HttpStatusCode.Unauthorized, "{}"),
                "/bills" => (HttpStatusCode.OK, "[]"),
                "/auth/sign-out" => SignOutAnswer(),
                "/me" => _signedOut ? (HttpStatusCode.Unauthorized, "") : (HttpStatusCode.OK, "{}"),
                _ => (HttpStatusCode.NotFound, ""),
            };
            if (request.RequestUri.AbsolutePath == "/bills") BillsAuthorization = auth;
            if (request.RequestUri.AbsolutePath == "/auth/sign-out") SignOutAuthorization = auth;
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

            (HttpStatusCode, string) SignOutAnswer()
            {
                _signedOut = true;
                return (HttpStatusCode.NoContent, "");
            }

            (HttpStatusCode, string) TokenAnswer(string? deviceToken)
            {
                LastDeviceToken = deviceToken;
                _signedOut = false;
                return RequireMfa && deviceToken != DeviceSecret
                    ? (HttpStatusCode.OK, JsonSerializer.Serialize(new { status = "mfa_required", challengeId = ChallengeId }))
                    : (HttpStatusCode.OK, JsonSerializer.Serialize(signedIn));
            }
        }
    }
}
