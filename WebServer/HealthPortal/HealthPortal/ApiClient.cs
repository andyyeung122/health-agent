using System.Text.Json;
using System.Text.Json.Serialization;

namespace HealthPortal;

public interface IApiClient
{
    Task<IReadOnlyList<BillDto>> GetBillsAsync(CancellationToken ct);
}

// Typed HttpClient for the WebAPI. Its base address comes from the Api:BaseUrl setting.
public class ApiClient(HttpClient http) : IApiClient
{
    // Must match the WebAPI's JSON: camelCase names, lowercase string enums.
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    // Throws HttpRequestException when the API is unreachable or returns a non-success status.
    public async Task<IReadOnlyList<BillDto>> GetBillsAsync(CancellationToken ct) =>
        await http.GetFromJsonAsync<List<BillDto>>("bills", JsonOptions, ct) ?? [];
}

// HealthPortal's own copy of the contract. The two apps share JSON, not an assembly.
public record BillDto(int Id, string ProviderName, string Description, DateOnly ServiceDate,
                      decimal BilledAmount, decimal? SavedAmount, BillStatus Status);

public enum BillStatus
{
    Uploaded,
    Reviewing,
    Negotiating,
    Resolved,
}
