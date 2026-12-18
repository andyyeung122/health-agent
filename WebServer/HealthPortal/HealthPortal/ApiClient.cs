using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal;

public interface IApiClient
{
    Task<IReadOnlyList<BillDto>> GetBillsAsync(CancellationToken ct);

    // null when the account was created; otherwise WebAPI's 400/409 ProblemDetails, to pass through.
    Task<ProblemDetails?> RegisterAsync(string email, string password, CancellationToken ct);

    // null when the email or password is wrong (WebAPI 401).
    Task<TokenResult?> GetTokenAsync(string email, string password, CancellationToken ct);

    Task SignOutAsync(string accessToken, CancellationToken ct);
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

    public async Task<ProblemDetails?> RegisterAsync(string email, string password, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/register", new { email, password }, JsonOptions, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
            return await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions, ct);
        response.EnsureSuccessStatusCode();
        return null;
    }

    public async Task<TokenResult?> GetTokenAsync(string email, string password, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/token", new { email, password }, JsonOptions, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<TokenResult>(JsonOptions, ct);
    }

    public async Task SignOutAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "auth/sign-out");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        (await http.SendAsync(request, ct)).EnsureSuccessStatusCode();
    }
}

// WebAPI's /auth/token answer: "ok" carries the token, "mfa_required" the challenge id.
public record TokenResult(string Status, string? AccessToken, DateTimeOffset? ExpiresAt, Guid? ChallengeId);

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
