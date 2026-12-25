using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using WebAPI.Savings;

namespace WebAPI.IntegrationTests;

public class SavingsTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static readonly SavingsSource Source = new("Medicare", "https://data.cms.gov/", "2024");
    private readonly Mock<ICmsClient> _cms = new();
    private readonly Mock<IRxNavClient> _rxNav = new();
    private readonly Mock<INadacClient> _nadac = new();

    // A signed-in client of an app whose sources are the mock.
    private async Task<HttpClient> Client(Action<IServiceCollection>? services = null)
    {
        var (_, _, token) = await fixture.CreateSignedInClient();
        var client = fixture.WithWebHostBuilder(b => b.ConfigureTestServices(services ?? (s => s.AddSingleton(_cms.Object).AddSingleton(_rxNav.Object).AddSingleton(_nadac.Object)))).CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    [Fact]
    public async Task Hospitals_TrimsTheName_AndReturnsTheMatches()
    {
        _cms.Setup(c => c.FindHospitalsAsync("Lakeside", "IL", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HospitalResult([new Hospital("LAKESIDE HOSPITAL", "CHICAGO", "(312) 555-0100", true)], false, Source));

        var response = await (await Client()).PostAsJsonAsync("/savings/hospitals", new { name = "  Lakeside ", state = "IL" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"hospitals":[{"name":"LAKESIDE HOSPITAL","city":"CHICAGO","phone":"(312) 555-0100","nonprofit":true}],"more":false,"source":{"name":"Medicare","url":"https://data.cms.gov/","asOf":"2024"}}""",
            await response.Content.ReadAsStringAsync(Ct));
    }

    [Theory]
    [InlineData("office", false)]
    [InlineData("facility", true)]
    public async Task Charges_NormalisesTheCode_AndUsesTheStatesName(string setting, bool facility)
    {
        _cms.Setup(c => c.GetChargeAsync("J1885", "Illinois", facility, It.IsAny<CancellationToken>()))
            .ReturnsAsync(new ChargeResult(null, new ChargeFigures(12.5m, 3m), "Injection", Source));

        var response = await (await Client()).PostAsJsonAsync("/savings/charges", new { code = " j1885 ", state = "IL", setting }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(JsonValueKind.Null, body.GetProperty("state").ValueKind);
        Assert.Equal(12.5m, body.GetProperty("national").GetProperty("averageCharge").GetDecimal());
    }

    private void RxNavFinds(string? brand, params string[] generics) =>
        _rxNav.Setup(c => c.FindGenericsAsync("advil", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new MedicineMatch(brand, generics.Select((g, i) => new GenericMedicine($"{i}", g)).ToList(), Source));

    private async Task<JsonElement> Medicine(HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await (await Client()).PostAsJsonAsync("/savings/medicines", new { name = " advil " }, Ct);
        Assert.Equal(expected, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    [Fact]
    public async Task Medicines_OneGeneric_ComesWithWhatPharmaciesPay()
    {
        RxNavFinds("Advil", "ibuprofen 200 MG Oral Tablet");
        _rxNav.Setup(c => c.GetProductCodesAsync("0", It.IsAny<CancellationToken>())).ReturnsAsync(["00113007471"]);
        _nadac.Setup(c => c.GetPriceAsync(new[] { "00113007471" }, It.IsAny<CancellationToken>())).ReturnsAsync(new PharmacyPrice(0.03189m, 0.04m, "EA", Source));

        Assert.Equal("""{"brand":"Advil","generic":"ibuprofen 200 MG Oral Tablet","choices":[],"more":false,"source":{"name":"Medicare","url":"https://data.cms.gov/","asOf":"2024"},"pharmacyCost":{"status":"ok","low":0.03189,"high":0.04,"unit":"EA","source":{"name":"Medicare","url":"https://data.cms.gov/","asOf":"2024"}}}""",
            (await Medicine()).GetRawText());
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(2, 2, false)]
    [InlineData(11, 10, true)]
    public async Task Medicines_WithoutExactlyOneGeneric_ListsUpToTen_AndAsksForNoPrice(int found, int listed, bool more)
    {
        RxNavFinds(null, Enumerable.Range(0, found).Select(i => $"ibuprofen {i}").ToArray());

        var body = await Medicine();

        Assert.Equal(JsonValueKind.Null, body.GetProperty("generic").ValueKind);
        Assert.Equal((listed, more), (body.GetProperty("choices").GetArrayLength(), body.GetProperty("more").GetBoolean()));
        _nadac.VerifyNoOtherCalls();
    }

    [Theory]
    [InlineData(false, "notFound")]
    [InlineData(true, "unavailable")]
    public async Task Medicines_WithoutAPrice_StillShowTheGeneric(bool down, string status)
    {
        RxNavFinds(null, "ibuprofen 200 MG Oral Tablet");
        _rxNav.Setup(c => c.GetProductCodesAsync("0", It.IsAny<CancellationToken>())).ReturnsAsync([]);
        if (down)
            _nadac.Setup(c => c.GetPriceAsync(It.IsAny<IReadOnlyList<string>>(), It.IsAny<CancellationToken>())).ThrowsAsync(new SavingsSourceException("data.medicaid.gov"));

        var body = await Medicine();

        Assert.Equal("ibuprofen 200 MG Oral Tablet", body.GetProperty("generic").GetString());
        Assert.Equal(status, body.GetProperty("pharmacyCost").GetProperty("status").GetString());
    }

    [Fact]
    public async Task Medicines_WhenTheNameCantBeLookedUp_Is502()
    {
        _rxNav.Setup(c => c.FindGenericsAsync("advil", It.IsAny<CancellationToken>())).ThrowsAsync(new SavingsSourceException("rxnav.nlm.nih.gov"));

        Assert.StartsWith("rxnav.nlm.nih.gov isn't answering", (await Medicine(HttpStatusCode.BadGateway)).GetProperty("title").GetString());
    }

    [Theory]
    [InlineData("medicines", """{"name":" ab "}""", "name")]
    [InlineData("medicines", "{}", "name")]
    [InlineData("hospitals", """{"name":"ab","state":"IL"}""", "name")]
    [InlineData("hospitals", """{"state":"IL"}""", "name")]
    [InlineData("hospitals", """{"name":"Lakeside","state":"XX"}""", "state")]
    [InlineData("hospitals", """{"name":"Lakeside"}""", "state")]
    [InlineData("charges", """{"code":"7372","state":"IL","setting":"office"}""", "code")]
    [InlineData("charges", """{"code":"73721&x","state":"IL","setting":"office"}""", "code")]
    [InlineData("charges", """{"code":"٧٣٧٢١","state":"IL","setting":"office"}""", "code")]
    [InlineData("charges", """{"code":"73721","state":"il","setting":"office"}""", "state")]
    [InlineData("charges", """{"code":"73721","state":"IL"}""", "setting")]
    public async Task EachFieldRule_Is400_AndAsksNobody(string lookup, string json, string field)
    {
        var response = await (await Client()).PostAsync($"/savings/{lookup}", new StringContent(json, Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Equal([field], errors.EnumerateObject().Select(e => e.Name));
        _cms.VerifyNoOtherCalls();
        _rxNav.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task SignedOut_Is401()
    {
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await fixture.CreateClient().PostAsJsonAsync("/savings/hospitals", new { name = "Lakeside", state = "IL" }, Ct)).StatusCode);
    }

    [Fact]
    public async Task The21stLookupInAMinute_Is429_ForThatUserOnly()
    {
        _cms.Setup(c => c.FindHospitalsAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new HospitalResult([], false, Source));
        var (_, _, first) = await fixture.CreateSignedInClient();
        var (_, _, second) = await fixture.CreateSignedInClient();
        var client = fixture.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton(_cms.Object))).CreateClient();
        Task<HttpResponseMessage> Search(string token)
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return client.PostAsJsonAsync("/savings/hospitals", new { name = "Lakeside", state = "IL" }, Ct);
        }

        for (var i = 0; i < 20; i++)
            Assert.Equal(HttpStatusCode.OK, (await Search(first)).StatusCode);
        var refused = await Search(first);

        Assert.Equal(HttpStatusCode.TooManyRequests, refused.StatusCode);
        Assert.Contains("20 times a minute", (await refused.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("title").GetString());
        Assert.Equal(HttpStatusCode.OK, (await Search(second)).StatusCode);
    }

    // The real client and the app's real logging settings; only the network is replaced.
    [Theory]
    [InlineData(HttpStatusCode.OK, HttpStatusCode.OK)]
    [InlineData(HttpStatusCode.ServiceUnavailable, HttpStatusCode.BadGateway)]
    public async Task SearchTerms_ReachNoLog(HttpStatusCode siteAnswers, HttpStatusCode expected)
    {
        var logs = new CapturedLogs();
        var client = await Client(s =>
        {
            s.AddSingleton<ILoggerProvider>(logs);
            s.AddHttpClient<ICmsClient, CmsClient>().ConfigurePrimaryHttpMessageHandler(() => new Site(siteAnswers));
            s.AddHttpClient<IRxNavClient, RxNavClient>().ConfigurePrimaryHttpMessageHandler(() => new Site(siteAnswers));
            s.AddHttpClient<INadacClient, NadacClient>().ConfigurePrimaryHttpMessageHandler(() => new Site(HttpStatusCode.ServiceUnavailable));
        });

        var hospitals = await client.PostAsJsonAsync("/savings/hospitals", new { name = "Zanzibar Clinic", state = "WY" }, Ct);
        var charges = await client.PostAsJsonAsync("/savings/charges", new { code = "J9876", state = "WY", setting = "office" }, Ct);

        var medicines = await client.PostAsJsonAsync("/savings/medicines", new { name = "Quuxamol 7 mg" }, Ct);

        Assert.Equal((expected, expected, expected), (hospitals.StatusCode, charges.StatusCode, medicines.StatusCode));
        Assert.NotEmpty(logs.Lines);
        Assert.DoesNotContain(logs.Lines, l => l.Contains("Zanzibar") || l.Contains("J9876") || l.Contains("uuxamol") || l.Contains("77001") || l.Contains("00113007471") || l.Contains("Wyoming"));
        Assert.Contains(logs.Lines, l => l.Contains($"Savings lookup failed: {(expected == HttpStatusCode.OK ? "data.medicaid.gov" : "rxnav.nlm.nih.gov")}"));
        if (expected == HttpStatusCode.BadGateway)
            Assert.Contains(logs.Lines, l => l.Contains("Savings lookup failed: data.cms.gov") && l.Contains("503"));
    }

    private sealed class Site(HttpStatusCode status) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(request.Headers.UserAgent.Count == 0 ? HttpStatusCode.Forbidden : status) // like the real site
            {
                Content = new StringContent(request.RequestUri!.AbsolutePath switch
                {
                    var p when p.EndsWith("/version.json") => """{"version":"07-Dec-2026"}""",
                    var p when p.EndsWith("/approximateTerm.json") => """{"approximateGroup":{"candidate":[{"rxcui":"77001","score":"12.5","rank":"1"}]}}""",
                    var p when p.EndsWith("/properties.json") => """{"properties":{"tty":"SCD"}}""",
                    var p when p.EndsWith("/related.json") => """{"relatedGroup":{"conceptGroup":[{"tty":"SCD","conceptProperties":[{"rxcui":"77001","name":"quuxamol 7 MG Oral Tablet"}]}]}}""",
                    var p when p.EndsWith("/ndcs.json") => """{"ndcGroup":{"ndcList":{"ndc":["00113007471"]}}}""",
                    var p when p.Contains("/metastore/") => """{"modified":"2026-10-26"}""",
                    var p when p.Contains("/datastore/") => """{"results":[]}""",
                    _ => "[]",
                }, Encoding.UTF8, "application/json"),
            });
    }

    private sealed class CapturedLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");
    }
}
