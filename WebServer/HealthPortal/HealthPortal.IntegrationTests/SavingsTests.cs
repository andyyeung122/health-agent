using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HealthPortal.IntegrationTests;

public class SavingsTests : IDisposable
{
    private const string Body = """{"name":"Lakeside","state":"IL"}""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly StubWebApi _webApi = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly List<(string Path, string? Authorization, string Body)> _forwarded = [];

    public SavingsTests()
    {
        _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
            .UseSetting("Api:BaseUrl", "http://webapi.test")
            .UseSetting("Alerts:EmailApiBaseUrl", "")
            .ConfigureTestServices(s => s.AddHttpClient<IApiClient, ApiClient>().ConfigurePrimaryHttpMessageHandler(() => _webApi)));
        WebApiAnswers(HttpStatusCode.OK, "{}");
    }

    public void Dispose() => _app.Dispose();

    private void WebApiAnswers(HttpStatusCode status, string body) => _webApi.Savings = async request =>
    {
        _forwarded.Add((request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(), await request.Content!.ReadAsStringAsync()));
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/problem+json") };
    };

    private static HttpRequestMessage Search(string lookup, string? csrf)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, $"/api/savings/{lookup}") { Content = new StringContent(Body, Encoding.UTF8, "application/json") };
        if (csrf is not null)
            request.Headers.Add("X-CSRF-Token", csrf);
        return request;
    }

    private async Task<(HttpClient Client, string Csrf)> SignedIn()
    {
        var client = _app.CreateClient();
        (await client.PostAsJsonAsync("/api/auth/sign-in", new { email = "a@example.com", password = "correct horse battery" }, Ct)).EnsureSuccessStatusCode();
        return (client, (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("csrfToken").GetString()!);
    }

    [Theory]
    [InlineData("hospitals")]
    [InlineData("charges")]
    [InlineData("medicines")]
    public async Task Lookups_NeedACookieAndTheCsrfToken_ThenForwardTheBody(string lookup)
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await _app.CreateClient().SendAsync(Search(lookup, "x"), Ct)).StatusCode);
        var (client, csrf) = await SignedIn();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Search(lookup, null), Ct)).StatusCode);
        Assert.Empty(_forwarded);

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Search(lookup, csrf), Ct)).StatusCode);

        Assert.Equal(($"/savings/{lookup}", $"Bearer {StubWebApi.AccessToken}", Body), Assert.Single(_forwarded));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.BadGateway)]
    public async Task Problems_PassThrough(HttpStatusCode status)
    {
        WebApiAnswers(status, """{"title":"Please wait."}""");
        var (client, csrf) = await SignedIn();

        var response = await client.SendAsync(Search("hospitals", csrf), Ct);

        Assert.Equal(status, response.StatusCode);
        Assert.Equal("""{"title":"Please wait."}""", await response.Content.ReadAsStringAsync(Ct));
    }
}
