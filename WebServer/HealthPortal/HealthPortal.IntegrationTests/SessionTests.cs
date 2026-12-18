using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
        .ConfigureTestServices(s =>
        {
            s.AddHttpClient<IApiClient, ApiClient>().ConfigurePrimaryHttpMessageHandler(() => _webApi);
            s.PostConfigure<CookieAuthenticationOptions>(CookieAuthenticationDefaults.AuthenticationScheme, o => o.TimeProvider = _clock);
        }));

    public void Dispose() => _app.Dispose();

    private async Task<HttpClient> SignedInClient()
    {
        var client = _app.CreateClient();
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

    [Fact]
    public async Task TwoSessions_GetDifferentCsrfTokens()
    {
        Assert.NotEqual(await CsrfToken(await SignedInClient()), await CsrfToken(await SignedInClient()));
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
        public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(1);
        public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;
        public string? BillsAuthorization { get; private set; }
        public string? SignOutAuthorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var auth = request.Headers.Authorization?.ToString();
            var (status, body) = request.RequestUri!.AbsolutePath switch
            {
                "/auth/token" => (HttpStatusCode.OK, JsonSerializer.Serialize(new { status = "ok", accessToken = AccessToken, expiresAt = Now() + Lifetime })),
                "/bills" => (HttpStatusCode.OK, "[]"),
                "/auth/sign-out" => (HttpStatusCode.NoContent, ""),
                _ => (HttpStatusCode.NotFound, ""),
            };
            if (request.RequestUri.AbsolutePath == "/bills") BillsAuthorization = auth;
            if (request.RequestUri.AbsolutePath == "/auth/sign-out") SignOutAuthorization = auth;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
