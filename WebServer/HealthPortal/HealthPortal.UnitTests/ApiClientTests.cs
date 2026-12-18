using System.Net;
using System.Text;

namespace HealthPortal.UnitTests;

public class ApiClientTests
{
    // A bill exactly as the WebAPI's GET /bills returns it.
    private const string ApiJson = """
        [{"id":3,"providerName":"Brookfield Family Clinic","description":"Annual physical and lab work","serviceDate":"2026-11-05","billedAmount":420.00,"savedAmount":null,"status":"uploaded"},
         {"id":1,"providerName":"Northgate Imaging","description":"MRI, left knee","serviceDate":"2026-10-02","billedAmount":1840.00,"savedAmount":612.50,"status":"negotiating"}]
        """;

    [Fact]
    public async Task GetBillsAsync_ParsesTheWebApiJsonContract()
    {
        var handler = new StubHandler(HttpStatusCode.OK, ApiJson);
        var client = new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://api.test") });

        var bills = await client.GetBillsAsync(TestContext.Current.CancellationToken);

        BillDto[] expected =
        [
            new(3, "Brookfield Family Clinic", "Annual physical and lab work", new DateOnly(2026, 11, 5), 420.00m, null, BillStatus.Uploaded),
            new(1, "Northgate Imaging", "MRI, left knee", new DateOnly(2026, 10, 2), 1840.00m, 612.50m, BillStatus.Negotiating),
        ];
        Assert.Equal(new Uri("http://api.test/bills"), handler.RequestedUri);
        Assert.Equal(expected, bills);
    }

    [Fact]
    public async Task GetBillsAsync_ThrowsHttpRequestException_OnServerError()
    {
        var client = new ApiClient(new HttpClient(new StubHandler(HttpStatusCode.InternalServerError, "")) { BaseAddress = new Uri("http://api.test") });

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetBillsAsync(TestContext.Current.CancellationToken));
    }

    private static ApiClient ClientFor(StubHandler handler) => new(new HttpClient(handler) { BaseAddress = new Uri("http://api.test") });

    [Fact]
    public async Task GetTokenAsync_ParsesOk_AndMapsWebApi401ToNull()
    {
        var ok = await ClientFor(new StubHandler(HttpStatusCode.OK,
            """{"status":"ok","accessToken":"jwt-value","expiresAt":"2026-12-18T13:00:00+00:00"}""")).GetTokenAsync("a@example.com", "pw", null, TestContext.Current.CancellationToken);
        var wrong = await ClientFor(new StubHandler(HttpStatusCode.Unauthorized, "{}")).GetTokenAsync("a@example.com", "pw", null, TestContext.Current.CancellationToken);

        Assert.Equal(new TokenResult("ok", "jwt-value", new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero), null), ok);
        Assert.Null(wrong);
    }

    [Fact]
    public async Task RegisterAsync_ReturnsWebApisConflictProblem()
    {
        var problem = await ClientFor(new StubHandler(HttpStatusCode.Conflict,
            """{"title":"An account with this email already exists.","status":409}""")).RegisterAsync("a@example.com", "pw", TestContext.Current.CancellationToken);

        Assert.Equal((409, "An account with this email already exists."), (problem?.Status, problem?.Title));
    }

    [Fact]
    public async Task SignOutAsync_SendsTheTokenAsBearer()
    {
        var handler = new StubHandler(HttpStatusCode.NoContent, "");

        await ClientFor(handler).SignOutAsync("jwt-value", TestContext.Current.CancellationToken);

        Assert.Equal(new Uri("http://api.test/auth/sign-out"), handler.RequestedUri);
        Assert.Equal("Bearer jwt-value", handler.Authorization);
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? RequestedUri { get; private set; }
        public string? Authorization { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestedUri = request.RequestUri;
            Authorization = request.Headers.Authorization?.ToString();
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
