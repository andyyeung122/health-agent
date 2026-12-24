using System.Net;
using System.Text;
using System.Text.Json;

namespace HealthPortal.IntegrationTests;

internal sealed class Clock : TimeProvider
{
    private DateTimeOffset _now = DateTimeOffset.UtcNow;
    public override DateTimeOffset GetUtcNow() => _now;
    public void Advance(TimeSpan by) => _now += by;
}

internal sealed class StubWebApi : HttpMessageHandler
{
    public const string AccessToken = "stub-jwt-for-tests";
    public const string RightCode = "AB3D5FGH";
    public const string DeviceSecret = "stub-device-secret";
    public static readonly Guid ChallengeId = Guid.NewGuid();
    public const string DownMessage = "connection refused (webapi.test:80)";
    public bool Down { get; set; }
    public bool RequireMfa { get; set; } // like WebAPI for an untrusted browser
    public TimeSpan Lifetime { get; set; } = TimeSpan.FromHours(1);
    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;
    public string? BillsAuthorization { get; private set; }
    public string? SignOutAuthorization { get; private set; }
    public string? LastDeviceToken { get; private set; }
    // Answers WebAPI's /bills/... routes (and POST /bills) when set; GET /bills keeps its fixed answer below.
    public Func<HttpRequestMessage, Task<HttpResponseMessage>>? Bills { get; set; }
    public Func<HttpRequestMessage, Task<HttpResponseMessage>>? Savings { get; set; } // answers /savings/...
    private bool _signedOut; // like user_sessions.signed_out_at for the one stub session

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Down) throw new HttpRequestException(DownMessage);
        var path = request.RequestUri!.AbsolutePath;
        if (Bills is not null && (path.StartsWith("/bills/") || (path == "/bills" && request.Method == HttpMethod.Post)))
            return await Bills(request); // before the JSON parsing below: uploads are multipart
        if (Savings is not null && path.StartsWith("/savings/"))
            return await Savings(request);
        var auth = request.Headers.Authorization?.ToString();
        var json = request.Content is null ? default : JsonDocument.Parse(await request.Content.ReadAsStringAsync(ct)).RootElement;
        var signedIn = new { status = "ok", accessToken = AccessToken, expiresAt = Now() + Lifetime };
        var (status, body) = request.RequestUri!.AbsolutePath switch
        {
            "/auth/token" => TokenAnswer(json.GetProperty("deviceToken").GetString()),
            "/auth/mfa/verify" when json.GetProperty("challengeId").GetGuid() == ChallengeId && json.GetProperty("code").GetString() == RightCode =>
                (HttpStatusCode.OK, JsonSerializer.Serialize(json.GetProperty("trustDevice").GetBoolean()
                    ? new { accessToken = AccessToken, expiresAt = Now() + Lifetime, deviceToken = (string?)DeviceSecret, deviceExpiresAt = (DateTimeOffset?)Now().AddDays(30) }
                    : new { accessToken = AccessToken, expiresAt = Now() + Lifetime, deviceToken = (string?)null, deviceExpiresAt = (DateTimeOffset?)null })),
            "/auth/mfa/verify" => (HttpStatusCode.Unauthorized, "{}"),
            "/bills" => (HttpStatusCode.OK, "[]"),
            "/auth/sign-out" => SignOutAnswer(),
            "/me" => _signedOut ? (HttpStatusCode.Unauthorized, "") : (HttpStatusCode.OK, "{}"),
            _ => (HttpStatusCode.NotFound, ""),
        };
        if (request.RequestUri.AbsolutePath == "/bills") BillsAuthorization = auth;
        if (request.RequestUri.AbsolutePath == "/auth/sign-out") SignOutAuthorization = auth;
        return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

        (HttpStatusCode, string) SignOutAnswer()
        {
            _signedOut = true;
            return (HttpStatusCode.NoContent, "");
        }

        (HttpStatusCode, string) TokenAnswer(string? deviceToken)
        {
            LastDeviceToken = deviceToken;
            _signedOut = false;
            return RequireMfa && deviceToken != DeviceSecret
                ? (HttpStatusCode.OK, JsonSerializer.Serialize(new { status = "mfa_required", challengeId = ChallengeId }))
                : (HttpStatusCode.OK, JsonSerializer.Serialize(signedIn));
        }
    }
}
