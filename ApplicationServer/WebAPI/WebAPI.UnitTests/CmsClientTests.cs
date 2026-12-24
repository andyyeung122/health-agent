using System.Net;
using System.Text;
using System.Text.Json;
using WebAPI.Savings;

namespace WebAPI.UnitTests;

// Answers are cut-down copies of what data.cms.gov returned on 2026-12-24.
public class CmsClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Stub _site = new();
    private readonly CmsClient _cms;

    public CmsClientTests() => _cms = new CmsClient(new HttpClient(_site)
    {
        BaseAddress = new Uri(CmsClient.BaseUrl), MaxResponseContentBufferSize = 100_000, Timeout = TimeSpan.FromMilliseconds(500),
    });

    private static string HospitalRow(string name, string ownership) =>
        $$"""{"facility_name":"{{name}}","citytown":"BOSTON","telephone_number":"(617) 726-2000","hospital_ownership":"{{ownership}}"}""";

    private static string ChargeRow(string level, string place, string geography, string charge, string allowed, string description = "Mri scan of leg joint") =>
        $$"""{"Rndrng_Prvdr_Geo_Lvl":"{{level}}","Rndrng_Prvdr_Geo_Desc":"{{geography}}","HCPCS_Desc":"{{description}}","Place_Of_Srvc":"{{place}}","Avg_Sbmtd_Chrg":"{{charge}}","Avg_Mdcr_Alowd_Amt":"{{allowed}}"}""";

    private static readonly string Knee = $"[{ChargeRow("National", "F", "National", "342.40965416", "62.576043128")},{ChargeRow("National", "O", "National", "1183.52035", "153.71319133")},"
        + $"{ChargeRow("State", "F", "Illinois", "395.58761393", "63.581453159")},{ChargeRow("State", "O", "Illinois", "1265.6874177", "129.26102617")},{ChargeRow("State", "O", "Ohio", "1", "2")}]";

    [Theory]
    [InlineData("Voluntary non-profit - Private", true)]
    [InlineData("Voluntary non-profit - Church", true)]
    [InlineData("Proprietary", false)]
    [InlineData("Government - Local", false)]
    public async Task Hospitals_AreMapped_WithTheDatasetsDate(string ownership, bool nonprofit)
    {
        _site.Post = $$"""{"results":[{{HospitalRow("MASSACHUSETTS GENERAL HOSPITAL", ownership)}}]}""";

        var result = await _cms.FindHospitalsAsync("massachusetts general", "MA", Ct);

        Assert.Equal(new Hospital("MASSACHUSETTS GENERAL HOSPITAL", "BOSTON", "(617) 726-2000", nonprofit), Assert.Single(result.Hospitals));
        Assert.False(result.More);
        Assert.Equal("2026-10-26", result.Source.AsOf);
    }

    [Fact]
    public async Task Hospitals_SendOnlyNameAndState_InTheBody_WithWildcardsEscaped()
    {
        await _cms.FindHospitalsAsync(@"50%_a\b", "MA", Ct);

        var (address, body) = Assert.Single(_site.Sent, s => s.Body is not null);
        Assert.Equal("https://data.cms.gov/provider-data/api/1/datastore/query/xubh-q36u/0", address);
        var conditions = JsonDocument.Parse(body!).RootElement.GetProperty("conditions").EnumerateArray()
            .Select(c => $"{c.GetProperty("property")} {c.GetProperty("operator")} {c.GetProperty("value")}");
        Assert.Equal([@"facility_name like %50\%\_a\\b%", "state = MA"], conditions);
        Assert.All(_site.Sent, s => Assert.DoesNotContain("50", s.Address));
    }

    [Fact]
    public async Task Hospitals_StopAtTen_AndSayThereAreMore()
    {
        _site.Post = $$"""{"results":[{{string.Join(',', Enumerable.Repeat(HospitalRow("MERCY", "Proprietary"), 11))}}]}""";

        var result = await _cms.FindHospitalsAsync("mercy", "MA", Ct);

        Assert.Equal(10, result.Hospitals.Count);
        Assert.True(result.More);
    }

    [Theory]
    [InlineData(false, 1265.69, 129.26, 1183.52, 153.71)]
    [InlineData(true, 395.59, 63.58, 342.41, 62.58)]
    public async Task Charge_PicksStateAndSetting_InWholeCents(bool facility, decimal charge, decimal allowed, decimal nationalCharge, decimal nationalAllowed)
    {
        _site.Get = Knee;

        var result = await _cms.GetChargeAsync("73721", "Illinois", facility, Ct);

        Assert.Equal(new ChargeFigures(charge, allowed), result.State);
        Assert.Equal(new ChargeFigures(nationalCharge, nationalAllowed), result.National);
        Assert.Equal("2024", result.Source.AsOf);
        // Only the code leaves: not the state, not the setting.
        Assert.EndsWith("/data?filter[HCPCS_Cd]=73721&size=500", Uri.UnescapeDataString(Assert.Single(_site.Sent).Address));
    }

    [Fact]
    public async Task Charge_WithoutTheState_KeepsTheNationalFigures_AndUnknownCodesAreEmpty()
    {
        _site.Get = Knee;
        var noState = await _cms.GetChargeAsync("73721", "Wyoming", false, Ct);
        Assert.Null(noState.State);
        Assert.NotNull(noState.National);

        _site.Get = "[]";
        var unknown = await _cms.GetChargeAsync("00000", "Illinois", false, Ct);
        Assert.Equal((null, null, null), (unknown.State, unknown.National, unknown.Description));
    }

    // CPT descriptions belong to the AMA and dental (D) ones to the ADA; the rest of HCPCS Level II is public domain.
    [Theory]
    [InlineData("73721", false)]
    [InlineData("0042T", false)]
    [InlineData("D0120", false)]
    [InlineData("J1885", true)]
    public async Task Charge_DescribesOnlyPublicDomainCodes(string code, bool described)
    {
        _site.Get = $"[{ChargeRow("National", "O", "National", "1", "1", "Some description")}]";

        Assert.Equal(described ? "Some description" : null, (await _cms.GetChargeAsync(code, "Illinois", false, Ct)).Description);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError, "{}")]
    [InlineData(HttpStatusCode.OK, "<html>maintenance</html>")]
    [InlineData(HttpStatusCode.OK, "null")]
    [InlineData(HttpStatusCode.OK, """{"results":[{"name":"renamed field"}]}""")]
    [InlineData(HttpStatusCode.OK, """[{"HCPCS_Cd":"73721"}]""")]
    [InlineData(HttpStatusCode.OK, """{"results":null}""")]
    [InlineData(HttpStatusCode.OK, "[null]")]
    [InlineData(HttpStatusCode.OK, "duplicate")]
    [InlineData(HttpStatusCode.OK, "too large")]
    [InlineData(HttpStatusCode.OK, "slow")]
    public async Task ABrokenAnswer_IsUnavailable_NeverNothingFound_AndNamesNoTerm(HttpStatusCode status, string body)
    {
        _site.Status = status;
        _site.Post = _site.Get = body switch
        {
            "too large" => $"[{string.Join(',', Enumerable.Repeat(ChargeRow("State", "O", "Ohio", "1", "2"), 1000))}]",
            "duplicate" => $"[{ChargeRow("National", "O", "National", "1", "2")},{ChargeRow("National", "O", "National", "3", "4")}]",
            _ => body,
        };
        _site.Delay = body == "slow" ? TimeSpan.FromSeconds(5) : TimeSpan.Zero;

        var hospitals = await Assert.ThrowsAsync<SavingsSourceException>(() => _cms.FindHospitalsAsync("secret-term", "MA", Ct));
        var charge = await Assert.ThrowsAsync<SavingsSourceException>(() => _cms.GetChargeAsync("73721", "Illinois", false, Ct));

        Assert.DoesNotContain("secret-term", hospitals.ToString());
        Assert.DoesNotContain("73721", charge.ToString());
    }

    private sealed class Stub : HttpMessageHandler
    {
        public string Post { get; set; } = """{"results":[]}""";
        public string Get { get; set; } = "[]";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public TimeSpan Delay { get; set; }
        public List<(string Address, string? Body)> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (Sent) Sent.Add((request.RequestUri!.AbsoluteUri, sent));
            await Task.Delay(Delay, ct);
            var metadata = request.RequestUri.AbsolutePath.Contains("/metastore/");
            var body = metadata ? """{"modified":"2026-10-26"}""" : sent is null ? Get : Post;
            return new HttpResponseMessage(metadata ? HttpStatusCode.OK : Status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
        }
    }
}
