using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;

namespace HealthPortal;

public interface IApiClient
{
    Task<IReadOnlyList<BillDto>> GetBillsAsync(CancellationToken ct);

    // Sends a request to WebAPI as it is and returns the answer unread, for the caller to stream back.
    // Throws HttpRequestException only when WebAPI is unreachable; every status code is returned.
    Task<HttpResponseMessage> ForwardAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct);

    // null when the account was created; otherwise WebAPI's 400/409 ProblemDetails, to pass through.
    Task<ProblemDetails?> RegisterAsync(string email, string password, CancellationToken ct);

    // null when the email or password is wrong (WebAPI 401). deviceToken is the trusted-device secret, if any.
    Task<TokenResult?> GetTokenAsync(string email, string password, string? deviceToken, CancellationToken ct);

    // null when the code is wrong or the challenge is dead (WebAPI 401).
    Task<MfaResult?> VerifyMfaAsync(Guid challengeId, string code, bool trustDevice, CancellationToken ct);

    // WebAPI's answer as is: 204 sent, 401 dead challenge, 429 too soon or too many, 503 email down.
    Task<HttpStatusCode> ResendMfaAsync(Guid challengeId, CancellationToken ct);

    Task SignOutAsync(string accessToken, CancellationToken ct);

    // false when WebAPI rejects the token (signed out, expired); throws when WebAPI is unreachable.
    Task<bool> IsSessionActiveAsync(string accessToken, CancellationToken ct);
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

    public Task<HttpResponseMessage> ForwardAsync(HttpMethod method, string path, HttpContent? content, CancellationToken ct) =>
        http.SendAsync(new HttpRequestMessage(method, path) { Content = content }, HttpCompletionOption.ResponseHeadersRead, ct);

    public async Task<ProblemDetails?> RegisterAsync(string email, string password, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/register", new { email, password }, JsonOptions, ct);
        if (response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict)
            return await response.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions, ct);
        response.EnsureSuccessStatusCode();
        return null;
    }

    public async Task<TokenResult?> GetTokenAsync(string email, string password, string? deviceToken, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/token", new { email, password, deviceToken }, JsonOptions, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;
        response.EnsureSuccessStatusCode(); // a 503 (code email not sent) keeps its StatusCode on the exception
        return await response.Content.ReadFromJsonAsync<TokenResult>(JsonOptions, ct);
    }

    public async Task<MfaResult?> VerifyMfaAsync(Guid challengeId, string code, bool trustDevice, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/mfa/verify", new { challengeId, code, trustDevice }, JsonOptions, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return null;
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadFromJsonAsync<MfaResult>(JsonOptions, ct);
    }

    public async Task<HttpStatusCode> ResendMfaAsync(Guid challengeId, CancellationToken ct)
    {
        using var response = await http.PostAsJsonAsync("auth/mfa/resend", new { challengeId }, JsonOptions, ct);
        return response.StatusCode;
    }

    public async Task SignOutAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "auth/sign-out");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        (await http.SendAsync(request, ct)).EnsureSuccessStatusCode();
    }

    public async Task<bool> IsSessionActiveAsync(string accessToken, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        using var response = await http.SendAsync(request, ct);
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            return false;
        response.EnsureSuccessStatusCode();
        return true;
    }
}

// WebAPI's /auth/token answer: "ok" carries the token, "mfa_required" the challenge id.
public record TokenResult(string Status, string? AccessToken, DateTimeOffset? ExpiresAt, Guid? ChallengeId);

// WebAPI's /auth/mfa/verify answer; the device fields are set only when trustDevice was asked for.
public record MfaResult(string AccessToken, DateTimeOffset ExpiresAt, string? DeviceToken, DateTimeOffset? DeviceExpiresAt);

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
