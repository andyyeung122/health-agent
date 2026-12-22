using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace HealthPortal.IntegrationTests;

// The BFF's bill routes forward to WebAPI as they are: body, Content-Type, status, ProblemDetails, download headers.
public class BillsTests : IDisposable
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly StubWebApi _webApi = new();
    private readonly WebApplicationFactory<Program> _app;
    private readonly List<(HttpMethod Method, string Path, string? Authorization, string? ContentType, byte[] Body)> _forwarded = [];

    public BillsTests() => _app = new WebApplicationFactory<Program>().WithWebHostBuilder(b => b
        .UseSetting("Api:BaseUrl", "http://webapi.test")
        .UseSetting("Alerts:EmailApiBaseUrl", "")
        .ConfigureTestServices(s => s.AddHttpClient<IApiClient, ApiClient>().ConfigurePrimaryHttpMessageHandler(() => _webApi)));

    public void Dispose() => _app.Dispose();

    // WebAPI answers every bill route with this; each forwarded request is recorded.
    private void WebApiAnswers(HttpStatusCode status, Func<HttpContent>? content = null) => _webApi.Bills = async request =>
    {
        _forwarded.Add((request.Method, request.RequestUri!.PathAndQuery, request.Headers.Authorization?.ToString(),
            request.Content?.Headers.ContentType?.ToString(), request.Content is null ? [] : await request.Content.ReadAsByteArrayAsync()));
        return new HttpResponseMessage(status) { Content = content?.Invoke() }; // a new body each time: answers are disposed
    };

    private async Task<(HttpClient Client, string Csrf)> SignedIn()
    {
        var client = _app.CreateClient();
        var signIn = await client.PostAsJsonAsync("/api/auth/sign-in", new { email = "a@example.com", password = "correct horse battery" }, Ct);
        Assert.Equal(HttpStatusCode.NoContent, signIn.StatusCode);
        var csrf = (await client.GetFromJsonAsync<JsonElement>("/api/me", Ct)).GetProperty("csrfToken").GetString()!;
        return (client, csrf);
    }

    private static HttpRequestMessage UploadRequest(string? csrf, byte[] file)
    {
        var form = new MultipartFormDataContent { { new StringContent("Northgate Imaging"), "providerName" }, { new ByteArrayContent(file), "file", "scan.pdf" } };
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/bills") { Content = form };
        if (csrf is not null)
            request.Headers.Add("X-CSRF-Token", csrf);
        return request;
    }

    private static StringContent Json(string json, string type = "application/json") =>
        new(json, Encoding.UTF8, type);

    [Fact]
    public async Task Upload_ForwardsBodyAndContentType_WithTheToken()
    {
        WebApiAnswers(HttpStatusCode.Created, () => Json("""{"id":7}"""));
        var (client, csrf) = await SignedIn();
        var file = new byte[200_000];
        Random.Shared.NextBytes(file);
        var request = UploadRequest(csrf, file);
        var sentType = request.Content!.Headers.ContentType!.ToString();
        var sentBody = await request.Content.ReadAsByteArrayAsync(Ct);

        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal("""{"id":7}""", await response.Content.ReadAsStringAsync(Ct));
        var forwarded = Assert.Single(_forwarded);
        Assert.Equal((HttpMethod.Post, "/bills", $"Bearer {StubWebApi.AccessToken}"), (forwarded.Method, forwarded.Path, forwarded.Authorization));
        Assert.Equal(sentType, forwarded.ContentType); // boundary included
        Assert.Equal(sentBody, forwarded.Body);
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.RequestEntityTooLarge)]
    public async Task StatusAndProblemDetails_PassThrough(HttpStatusCode status)
    {
        const string problem = """{"title":"One or more validation errors occurred.","errors":{"file":["Choose a PDF, JPEG or PNG file of up to 10 MB."]}}""";
        WebApiAnswers(status, () => Json(problem, "application/problem+json"));
        var (client, csrf) = await SignedIn();

        foreach (var response in new[] { await client.SendAsync(UploadRequest(csrf, [1, 2, 3]), Ct), await client.GetAsync("/api/bills/7", Ct) })
        {
            Assert.Equal(status, response.StatusCode);
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            Assert.Equal(problem, await response.Content.ReadAsStringAsync(Ct));
        }
        Assert.Equal(["/bills", "/bills/7"], _forwarded.Select(f => f.Path));
    }

    [Fact]
    public async Task Download_KeepsItsHeaders()
    {
        var png = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47, 1, 2, 3]);
        png.Headers.ContentType = new MediaTypeHeaderValue("image/png");
        png.Headers.ContentDisposition = new ContentDispositionHeaderValue("attachment") { FileName = "bill-7.png" };
        _webApi.Bills = _ =>
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = png };
            answer.Headers.Add("X-Content-Type-Options", "nosniff");
            return Task.FromResult(answer);
        };
        var (client, _) = await SignedIn();

        var response = await client.GetAsync("/api/bills/7/file", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47, 1, 2, 3 }, await response.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal("image/png", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("attachment", response.Content.Headers.ContentDisposition?.DispositionType);
        Assert.Equal("bill-7.png", response.Content.Headers.ContentDisposition?.FileName);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Theory]
    [InlineData("POST", "/api/bills")]
    [InlineData("GET", "/api/bills/7")]
    [InlineData("GET", "/api/bills/7/file")]
    [InlineData("POST", "/api/bills/7/line-items")]
    [InlineData("DELETE", "/api/bills/7/line-items/3")]
    [InlineData("PATCH", "/api/bills/7/status")]
    public async Task WithoutACookie_Is401_AndWebApiIsNotCalled(string method, string path)
    {
        WebApiAnswers(HttpStatusCode.OK);
        var client = _app.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Empty(_forwarded);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("wrong-token")]
    public async Task Upload_WithoutTheCsrfToken_Is403_AndWebApiIsNotCalled(string? csrf)
    {
        WebApiAnswers(HttpStatusCode.Created, () => Json("""{"id":7}"""));
        var (client, _) = await SignedIn();

        var response = await client.SendAsync(UploadRequest(csrf, [1, 2, 3]), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_forwarded);
    }

    [Fact]
    public async Task LineItems_AreForwarded_WithTheirBody()
    {
        WebApiAnswers(HttpStatusCode.Created, () => Json("""{"id":3}"""));
        var (client, csrf) = await SignedIn();
        var add = new HttpRequestMessage(HttpMethod.Post, "/api/bills/7/line-items") { Content = Json("""{"description":"MRI","amount":10.5}""") };
        add.Headers.Add("X-CSRF-Token", csrf);
        var remove = new HttpRequestMessage(HttpMethod.Delete, "/api/bills/7/line-items/3");
        remove.Headers.Add("X-CSRF-Token", csrf);

        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(add, Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(remove, Ct)).StatusCode); // whatever WebAPI answers

        Assert.Equal([(HttpMethod.Post, "/bills/7/line-items"), (HttpMethod.Delete, "/bills/7/line-items/3")], _forwarded.Select(f => (f.Method, f.Path)));
        Assert.Equal("""{"description":"MRI","amount":10.5}""", Encoding.UTF8.GetString(_forwarded[0].Body));
        Assert.StartsWith("application/json", _forwarded[0].ContentType);
        Assert.All(_forwarded, f => Assert.Equal($"Bearer {StubWebApi.AccessToken}", f.Authorization));
    }

    [Theory]
    [InlineData("POST", "/api/bills/7/line-items")]
    [InlineData("DELETE", "/api/bills/7/line-items/3")]
    [InlineData("PATCH", "/api/bills/7/status")]
    public async Task LineItemChanges_WithoutTheCsrfToken_Are403(string method, string path)
    {
        WebApiAnswers(HttpStatusCode.NoContent);
        var (client, _) = await SignedIn();

        var response = await client.SendAsync(new HttpRequestMessage(new HttpMethod(method), path) { Content = Json("{}") }, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(_forwarded);
    }

    [Fact]
    public async Task StatusChange_IsForwarded_WithItsBody()
    {
        WebApiAnswers(HttpStatusCode.Conflict, () => Json("""{"title":"A bill moves one step at a time."}""", "application/problem+json"));
        var (client, csrf) = await SignedIn();
        var move = new HttpRequestMessage(HttpMethod.Patch, "/api/bills/7/status") { Content = Json("""{"status":"resolved","savedAmount":612.5}""") };
        move.Headers.Add("X-CSRF-Token", csrf);

        var response = await client.SendAsync(move, Ct);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var forwarded = Assert.Single(_forwarded);
        Assert.Equal((HttpMethod.Patch, "/bills/7/status"), (forwarded.Method, forwarded.Path));
        Assert.Equal("""{"status":"resolved","savedAmount":612.5}""", Encoding.UTF8.GetString(forwarded.Body));
    }

    [Fact]
    public async Task WebApiUnreachable_Is502()
    {
        _webApi.Bills = _ => throw new HttpRequestException(StubWebApi.DownMessage);
        var (client, csrf) = await SignedIn();

        foreach (var response in new[] { await client.SendAsync(UploadRequest(csrf, [1, 2, 3]), Ct), await client.GetAsync("/api/bills/7", Ct), await client.GetAsync("/api/bills/7/file", Ct) })
        {
            Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
            Assert.DoesNotContain(StubWebApi.DownMessage, await response.Content.ReadAsStringAsync(Ct));
        }
    }
}
