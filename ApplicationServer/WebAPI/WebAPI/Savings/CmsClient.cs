using System.Globalization;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace WebAPI.Savings;

public interface ICmsClient
{
    // Both throw SavingsSourceException when CMS gives no usable answer; no match is an empty result.
    Task<HospitalResult> FindHospitalsAsync(string name, string stateCode, CancellationToken ct);
    Task<ChargeResult> GetChargeAsync(string code, string stateName, bool facility, CancellationToken ct);
}

public record Hospital(string Name, string City, string? Phone, bool Nonprofit);
public record HospitalResult(IReadOnlyList<Hospital> Hospitals, bool More, SavingsSource Source);

public record ChargeFigures(decimal AverageCharge, decimal MedicareAllowed);
public record ChargeResult(ChargeFigures? State, ChargeFigures? National, string? Description, SavingsSource Source);

// Public data from the Centers for Medicare & Medicaid Services. Its HttpClient writes no logs (see Program.cs).
public partial class CmsClient(HttpClient http) : ICmsClient
{
    public const string BaseUrl = "https://data.cms.gov/";
    public const int MaxHospitals = 10;
    private const string Site = "data.cms.gov";
    private const string HospitalDataset = "xubh-q36u";

    // Yearly job: CMS publishes a new year each spring under a new id. The id and its year belong together.
    private const string ChargesDataset = "0c75b0b3-b40f-4007-a5ac-f9f2fed95862";
    private const string ChargesYear = "2024";

    public Task<HospitalResult> FindHospitalsAsync(string name, string stateCode, CancellationToken ct) =>
        SavingsSourceException.Guard(Site, async () =>
        {
            var query = new
            {
                conditions = new object[]
                {
                    new { property = "facility_name", @operator = "like", value = $"%{EscapeLike(name)}%" },
                    new { property = "state", @operator = "=", value = stateCode },
                },
                properties = new[] { "facility_name", "citytown", "telephone_number", "hospital_ownership" },
                sorts = new[] { new { property = "facility_name", order = "asc" } },
                limit = MaxHospitals + 1, // one extra tells us there are more
                schema = false,
                query = false,
            };
            var about = SavingsJson.Get<Dataset>(http, $"provider-data/api/1/metastore/schemas/dataset/items/{HospitalDataset}", ct);
            using var response = await http.PostAsJsonAsync($"provider-data/api/1/datastore/query/{HospitalDataset}/0", query, ct);
            var rows = (await SavingsJson.Read<HospitalRows>(response, ct)).Results;
            var hospitals = rows.Take(MaxHospitals).Select(r => new Hospital(r.FacilityName, r.CityTown, r.TelephoneNumber,
                r.HospitalOwnership.StartsWith("Voluntary non-profit", StringComparison.Ordinal))).ToList();
            return new HospitalResult(hospitals, rows.Count > MaxHospitals,
                new SavingsSource("Medicare Hospital General Information", $"{BaseUrl}provider-data/dataset/{HospitalDataset}", (await about).Modified));
        }, ct);

    // Asks for every state, then picks: only the code leaves our server.
    public Task<ChargeResult> GetChargeAsync(string code, string stateName, bool facility, CancellationToken ct) =>
        SavingsSourceException.Guard(Site, async () =>
        {
            var rows = await SavingsJson.Get<List<ChargeRow>>(http,
                $"data-api/v1/dataset/{ChargesDataset}/data?filter[HCPCS_Cd]={Uri.EscapeDataString(code)}&size=500", ct);
            var here = rows.Where(r => r.Place == (facility ? "F" : "O")).ToList();
            return new ChargeResult(
                Figures(here.SingleOrDefault(r => r.Level == "State" && r.Geography == stateName)),
                Figures(here.SingleOrDefault(r => r.Level == "National")),
                PublicDomainCode().IsMatch(code) ? rows.FirstOrDefault()?.Description : null,
                new SavingsSource("Medicare Physician & Other Practitioners",
                    $"{BaseUrl}provider-summary-by-type-of-service/medicare-physician-other-practitioners/medicare-physician-other-practitioners-by-geography-and-service",
                    ChargesYear));
        }, ct);

    private static ChargeFigures? Figures(ChargeRow? row) =>
        row is null ? null : new(Dollars(row.AverageCharge), Dollars(row.MedicareAllowed));

    private static decimal Dollars(string value) =>
        decimal.Round(decimal.Parse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture), 2, MidpointRounding.AwayFromZero);

    private static string EscapeLike(string text) => text.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_");

    // HCPCS Level II is public domain. CPT (starts with a digit) belongs to the AMA and D codes to the ADA:
    // their descriptions must not be shown without a licence.
    [GeneratedRegex("^[A-CE-Z][0-9]{4}$")]
    private static partial Regex PublicDomainCode();

    private record Dataset(string Modified);
    private record HospitalRows(List<HospitalRow> Results);
    private record HospitalRow(
        [property: JsonPropertyName("facility_name")] string FacilityName,
        [property: JsonPropertyName("citytown")] string CityTown,
        [property: JsonPropertyName("telephone_number")] string? TelephoneNumber,
        [property: JsonPropertyName("hospital_ownership")] string HospitalOwnership);
    private record ChargeRow(
        [property: JsonPropertyName("Rndrng_Prvdr_Geo_Lvl")] string Level,
        [property: JsonPropertyName("Rndrng_Prvdr_Geo_Desc")] string Geography,
        [property: JsonPropertyName("HCPCS_Desc")] string Description,
        [property: JsonPropertyName("Place_Of_Srvc")] string Place,
        [property: JsonPropertyName("Avg_Sbmtd_Chrg")] string AverageCharge,
        [property: JsonPropertyName("Avg_Mdcr_Alowd_Amt")] string MedicareAllowed);
}
