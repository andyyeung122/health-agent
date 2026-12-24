using System.Text.Json;

namespace WebAPI.Savings;

// Where a result comes from and how old its data is; shown with every result.
public record SavingsSource(string Name, string Url, string AsOf);

// A source is down, slow, or answered something we don't understand. Never "nothing found".
// Carries no search term: it can reveal a health condition, and this ends up in the log.
public class SavingsSourceException(string source, Exception? cause = null)
    : Exception($"{source} gave no usable answer ({cause?.GetType().Name} {(int?)(cause as HttpRequestException)?.StatusCode}).")
{
    public string Site { get; } = source;

    // Runs one lookup; every failure becomes this exception, except the caller giving up.
    public static async Task<T> Guard<T>(string site, Func<Task<T>> lookup, CancellationToken ct)
    {
        try
        {
            return await lookup();
        }
        // Any exception: outside data can be wrong in more ways than we can list. The log keeps the type.
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            throw new SavingsSourceException(site, ex);
        }
    }
}

public static class SavingsJson
{
    // A missing or null field we rely on is a broken source (JsonException), not an empty value.
    private static readonly JsonSerializerOptions Strict = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    public static async Task<T> Get<T>(HttpClient http, string address, CancellationToken ct)
    {
        using var response = await http.GetAsync(address, ct); // buffered, so the client's size limit applies
        return await Read<T>(response, ct);
    }

    public static async Task<T> Read<T>(HttpResponseMessage response, CancellationToken ct) =>
        await response.EnsureSuccessStatusCode().Content.ReadFromJsonAsync<T>(Strict, ct) ?? throw new JsonException("null");
}
