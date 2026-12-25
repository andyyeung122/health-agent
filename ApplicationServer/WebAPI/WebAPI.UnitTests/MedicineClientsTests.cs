using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;
using WebAPI.Savings;

namespace WebAPI.UnitTests;

// Answers are cut-down copies of what the two sites returned on 2026-12-25.
public class MedicineClientsTests
{
    private const string Tablet = "ibuprofen 200 MG Oral Tablet";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Stub _site = new();
    private readonly RxNavClient _rxNav;
    private readonly NadacClient _nadac;

    public MedicineClientsTests()
    {
        HttpClient Http(string baseUrl) => new(_site) { BaseAddress = new Uri(baseUrl), MaxResponseContentBufferSize = 100_000, Timeout = TimeSpan.FromMilliseconds(500) };
        _rxNav = new RxNavClient(Http(RxNavClient.BaseUrl));
        _nadac = new NadacClient(Http(NadacClient.BaseUrl), new MemoryCache(new MemoryCacheOptions()));
        _site.Answers["version.json"] = """{"version":"07-Dec-2026","apiVersion":"3.1.359"}""";
    }

    private void Candidates(params (string Rxcui, string Score, string Rank)[] found) => _site.Answers["approximateTerm.json"] = JsonSerializer.Serialize(new
    {
        approximateGroup = new { inputTerm = (string?)null, candidate = found.Select(c => new { rxcui = c.Rxcui, score = c.Score, rank = c.Rank }) },
    });

    private void Concept(string rxcui, string tty, string[] generics, params string[] brands)
    {
        _site.Answers[$"rxcui/{rxcui}/properties.json"] = JsonSerializer.Serialize(new { properties = new { rxcui, tty } });
        _site.Answers[$"rxcui/{rxcui}/related.json"] = JsonSerializer.Serialize(new
        {
            relatedGroup = new
            {
                conceptGroup = new object[]
                {
                    new { tty = "BN", conceptProperties = brands.Select(b => new { rxcui = b, name = b }) },
                    generics.Length == 0 ? new { tty = "SCD" } : new { tty = "SCD", conceptProperties = generics.Select(g => new { rxcui = $"id of {g}", name = g }) },
                },
            },
        });
    }

    private async Task<(string? Brand, string[] Generics)> Find(string name)
    {
        var match = await _rxNav.FindGenericsAsync(name, Ct);
        return (match.Brand, match.Generics.Select(g => g.Name).ToArray());
    }

    [Fact]
    public async Task ABrand_GivesItsGeneric_WithTheDataDate()
    {
        Candidates(("153008", "13.52", "1"), ("153008", "13.52", "1"), ("565143", "12.61", "6"));
        Concept("153008", "SBD", [Tablet], "Advil");

        var match = await _rxNav.FindGenericsAsync("advil 200 mg tablet & more", Ct);

        Assert.Equal("Advil", match.Brand);
        Assert.Equal(new GenericMedicine($"id of {Tablet}", Tablet), Assert.Single(match.Generics));
        Assert.Equal("2026-12-07", match.Source.AsOf);
        Assert.Contains(_site.Sent, s => s.Address == "https://rxnav.nlm.nih.gov/REST/approximateTerm.json?term=advil%20200%20mg%20tablet%20%26%20more&maxEntries=20&option=1");
    }

    [Fact]
    public async Task AGenericTypedDirectly_NamesNoBrand()
    {
        Candidates(("310965", "11.44", "1"));
        Concept("310965", "SCD", [Tablet], "Advil", "Motrin");

        Assert.Equivalent((null as string, new[] { Tablet }), await Find("ibuprofen 200 mg tablet"));
    }

    [Fact]
    public async Task ANameWithoutAStrength_GivesEveryProduct_AndTiedMatchesAreMerged()
    {
        Candidates(("1", "13.36", "1"), ("2", "13.36", "1"), ("3", "12", "2"));
        Concept("1", "BN", [Tablet, "ibuprofen 100 MG Oral Tablet"], "Advil");
        Concept("2", "SBDC", [Tablet], "Advil");

        var (brand, generics) = await Find("advil");

        Assert.Equal("Advil", brand);
        Assert.Equal(["ibuprofen 100 MG Oral Tablet", Tablet], generics);
    }

    [Fact]
    public async Task Combinations_AreLeftOut_UnlessTheyAreAllThereIs()
    {
        Candidates(("1", "11.92", "1"));
        Concept("1", "SCDC", ["atorvastatin 20 MG Oral Tablet", "atorvastatin 20 MG / ezetimibe 10 MG Oral Tablet"]);
        Assert.Equal(["atorvastatin 20 MG Oral Tablet"], (await Find("atorvastatin 20 mg")).Generics);

        Concept("1", "BN", ["acetaminophen 250 MG / aspirin 250 MG / caffeine 65 MG Oral Tablet"], "Excedrin");
        Assert.Single((await Find("excedrin")).Generics);
    }

    // "asprin 81 mg" really scores 5.9, for acetaminophen 325 MG.
    [Theory]
    [InlineData("5.894", false)]
    [InlineData("8.522", true)]
    public async Task AWeakMatch_IsNothingFound(string score, bool found)
    {
        Candidates(("1", score, "1"));
        Concept("1", "SCD", ["acetaminophen 325 MG Oral Tablet"]);

        Assert.Equal(found, (await Find("something")).Generics.Length == 1);
    }

    // "advil 300 mg" really matches Advil 200 mg.
    [Theory]
    [InlineData("advil 300 mg tablet", Tablet, false)]
    [InlineData("advil 20 mg", Tablet, false)]
    [InlineData("advil 200mg", Tablet, true)]
    [InlineData("advil 0.2 g", Tablet, true)]
    [InlineData("synthroid 50 mcg", "levothyroxine sodium 0.05 MG Oral Tablet", true)]
    [InlineData("synthroid 5 mg", "levothyroxine sodium 0.05 MG Oral Tablet", false)]
    [InlineData("metformin 1,000 mg", "metformin hydrochloride 1000 MG Oral Tablet", true)]
    [InlineData("tylenol 160 mg/5 ml", "acetaminophen 32 MG/ML Oral Suspension", true)]
    [InlineData("tylenol 160 mg per 5 ml", "acetaminophen 32 MG/ML Oral Suspension", true)]
    public async Task AProductOfAnotherStrength_IsNeverShown(string typed, string product, bool shown)
    {
        Candidates(("1", "12", "1"));
        Concept("1", "SBD", [product], "Brand");

        Assert.Equivalent(shown ? ("Brand", new[] { product }) : (null as string, Array.Empty<string>()), await Find(typed));
    }

    [Fact]
    public async Task NoCandidates_NoProducts_AndNoCodes_AreEmpty()
    {
        _site.Answers["approximateTerm.json"] = """{"approximateGroup":{"inputTerm":null}}""";
        Assert.Empty((await Find("wheelchair")).Generics);

        Candidates(("11253", "12.99", "1"));
        Concept("11253", "IN", []);
        Assert.Empty((await Find("vitamin d")).Generics);

        _site.Answers["rxcui/9/ndcs.json"] = """{"ndcGroup":{"rxcui":null,"ndcList":{}}}""";
        Assert.Empty(await _rxNav.GetProductCodesAsync("9", Ct));
    }

    private static string Dataset(string id, string title) => $$"""{"title":"{{title}}","identifier":"{{id}}"}""";
    private static string Row(string price, string date, string unit = "EA") => $$"""{"nadac_per_unit":"{{price}}","pricing_unit":"{{unit}}","as_of_date":"{{date}}"}""";
    private static string Rows(params string[] rows) => $$"""{"results":[{{string.Join(',', rows)}}]}""";

    private void Datasets() => _site.Answers["api/1/search"] =
        $"{{\"results\":{{\"a\":{Dataset("old", "NADAC (National Average Drug Acquisition Cost) 2026")},\"b\":{Dataset("other", "NADAC Comparison")},"
        + $"\"c\":{Dataset("new", "NADAC (National Average Drug Acquisition Cost) 2027")},\"d\":{Dataset("first", "First Time NADAC Rates")}}}}}";

    [Fact]
    public async Task Price_IsTheNewestWeeks_FromTheNewestDataset_FoundOnce()
    {
        Datasets();
        _site.Answers["query/new/0"] = Rows(Row("0.03189", "2027-01-06"), Row("0.04", "2027-01-06"), Row("9", "2026-12-30"));

        var price = await _nadac.GetPriceAsync(["00113007471", "00113007478"], Ct);
        await _nadac.GetPriceAsync(["1"], Ct);

        Assert.Equal((0.03189m, 0.04m, "EA", "2027-01-06"), (price!.Low, price.High, price.Unit, price.Source.AsOf));
        Assert.Equal("https://data.medicaid.gov/dataset/new", price.Source.Url);
        Assert.Single(_site.Sent, s => s.Address.Contains("api/1/search"));
        var sent = Assert.Single(_site.Sent, s => s.Body?.Contains("00113007471") == true);
        Assert.Contains("""[{"property":"ndc","operator":"in","value":["00113007471","00113007478"]}]""", sent.Body);
    }

    [Theory]
    [InlineData("""{"results":[]}""")]
    [InlineData(null)] // 404: listed, but not loaded
    public async Task ANewYearsEmptyDataset_FallsBackToThePreviousYear(string? newDataset)
    {
        Datasets();
        if (newDataset is not null)
            _site.Answers["query/new/0"] = newDataset;
        _site.Answers["query/old/0"] = Rows(Row("0.03", "2026-12-30"));

        Assert.Equal("2026-12-30", (await _nadac.GetPriceAsync(["1"], Ct))!.Source.AsOf);
    }

    [Fact]
    public async Task Price_WithoutCodes_IsNull_AndAsksNobody()
    {
        Assert.Null(await _nadac.GetPriceAsync([], Ct));
        Assert.Empty(_site.Sent);
    }

    [Theory]
    [InlineData("<html>maintenance</html>")]
    [InlineData("null")]
    [InlineData("""{"renamed":1}""")]
    [InlineData("""{"results":[null]}""")]
    [InlineData("slow")]
    [InlineData("too large")]
    public async Task ABrokenAnswer_IsUnavailable_AndNamesNoTerm(string body)
    {
        Datasets();
        _site.Answers["query/new/0"] = _site.Answers["approximateTerm.json"] = _site.Answers["ndcs.json"] =
            body == "too large" ? $"\"{new string('x', 200_000)}\"" : body;
        _site.Delay = body == "slow" ? TimeSpan.FromSeconds(5) : TimeSpan.Zero;

        var failures = new[]
        {
            await Assert.ThrowsAsync<SavingsSourceException>(() => _rxNav.FindGenericsAsync("secret-term", Ct)),
            await Assert.ThrowsAsync<SavingsSourceException>(() => _rxNav.GetProductCodesAsync("secret-term", Ct)),
            await Assert.ThrowsAsync<SavingsSourceException>(() => _nadac.GetPriceAsync(["secret-term"], Ct)),
        };

        Assert.All(failures, f => Assert.DoesNotContain("secret-term", f.ToString()));
    }

    // Answers by the end of the path or a part of it; anything else is a 404.
    private sealed class Stub : HttpMessageHandler
    {
        public Dictionary<string, string> Answers { get; } = [];
        public TimeSpan Delay { get; set; }
        public List<(string Address, string? Body)> Sent { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var sent = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
            lock (Sent) Sent.Add((request.RequestUri!.AbsoluteUri, sent));
            await Task.Delay(Delay, ct);
            var answer = Answers.FirstOrDefault(a => request.RequestUri.AbsolutePath.EndsWith(a.Key)).Value;
            return new HttpResponseMessage(answer is null ? HttpStatusCode.NotFound : HttpStatusCode.OK) { Content = new StringContent(answer ?? "", Encoding.UTF8, "application/json") };
        }
    }
}
