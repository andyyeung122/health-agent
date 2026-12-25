using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

namespace WebAPI.Savings;

public interface INadacClient
{
    // Null when none of the products is on the list. Throws SavingsSourceException when the site gives no usable answer.
    Task<PharmacyPrice?> GetPriceAsync(IReadOnlyList<string> productCodes, CancellationToken ct);
}

// What pharmacies pay per unit: EA (one tablet, capsule...), ML or GM. Low and High differ when the products don't share a price.
public record PharmacyPrice(decimal Low, decimal High, string Unit, SavingsSource Source);

// The National Average Drug Acquisition Cost, published weekly on data.medicaid.gov.
public partial class NadacClient(HttpClient http, IMemoryCache cache) : INadacClient
{
    public const string BaseUrl = "https://data.medicaid.gov/";
    private const string Site = "data.medicaid.gov";

    public Task<PharmacyPrice?> GetPriceAsync(IReadOnlyList<string> productCodes, CancellationToken ct) =>
        SavingsSourceException.Guard(Site, async () =>
        {
            if (productCodes.Count == 0)
                return null;
            var dataset = await cache.GetOrCreateAsync("nadac-dataset", entry =>
            {
                entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromDays(1);
                return NewestDataset(ct);
            });
            var rows = await Query<Price>(dataset!, new
            {
                conditions = new[] { new { property = "ndc", @operator = "in", value = productCodes } },
                properties = new[] { "nadac_per_unit", "pricing_unit", "as_of_date" },
                sorts = new[] { new { property = "as_of_date", order = "desc" } },
                limit = 500, // the newest week, with room to spare
                schema = false,
                query = false,
            }, ct);
            if (rows.Count == 0)
                return null;
            var prices = rows.Where(r => r.AsOf == rows[0].AsOf && r.Unit == rows[0].Unit)
                .Select(r => decimal.Parse(r.PerUnit, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture)).ToList();
            return new PharmacyPrice(prices.Min(), prices.Max(), rows[0].Unit,
                new SavingsSource("NADAC, Medicaid", $"{BaseUrl}dataset/{dataset}", rows[0].AsOf));
        }, ct);

    // A new dataset, with a new id, starts each January and can be empty at first.
    private async Task<string> NewestDataset(CancellationToken ct)
    {
        var found = await SavingsJson.Get<Search>(http, "api/1/search?fulltext=NADAC&page-size=50", ct);
        foreach (var dataset in found.Results.Values.Where(d => YearlyTitle().IsMatch(d.Title)).OrderByDescending(d => d.Title, StringComparer.Ordinal).Take(2))
        {
            try
            {
                if ((await Query<AnyRow>(dataset.Identifier, new { properties = new[] { "as_of_date" }, limit = 1, schema = false, query = false }, ct)).Count > 0)
                    return dataset.Identifier;
            }
            catch (HttpRequestException ex) when ((int?)ex.StatusCode is >= 400 and < 500)
            {
                // Listed, but its data isn't loaded yet.
            }
        }
        throw new JsonException("no dataset");
    }

    private async Task<List<T>> Query<T>(string dataset, object query, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync($"api/1/datastore/query/{Uri.EscapeDataString(dataset)}/0", query, ct);
        return (await SavingsJson.Read<Rows<T>>(response, ct)).Results;
    }

    [GeneratedRegex(@"^NADAC \(National Average Drug Acquisition Cost\) 20[0-9]{2}$")]
    private static partial Regex YearlyTitle();

    private record Search(Dictionary<string, Dataset> Results);
    private record Dataset(string Title, string Identifier);
    private record Rows<T>(List<T> Results);
    private record AnyRow;
    private record Price(
        [property: JsonPropertyName("nadac_per_unit")] string PerUnit,
        [property: JsonPropertyName("pricing_unit")] string Unit,
        [property: JsonPropertyName("as_of_date")] string AsOf);
}
