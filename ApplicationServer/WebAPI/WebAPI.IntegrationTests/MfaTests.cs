using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Moq;
using WebAPI.Auth;
using WebAPI.Data;

namespace WebAPI.IntegrationTests;

public class MfaTests(PostgresFixture fixture)
{
    private const string Password = PostgresFixture.Password;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private static string NewEmail() => $"user-{Guid.NewGuid():N}@example.com";

    private readonly Clock _clock = new();
    private readonly LogCapture _logs = new();

    // The API with a clock the test can move, and every log line kept for inspection.
    private WebApplicationFactory<Program> App() => fixture.WithWebHostBuilder(b => b
        .ConfigureLogging(l => l.AddProvider(_logs))
        .ConfigureTestServices(s => s.AddSingleton<TimeProvider>(_clock)));

    private static async Task<(HttpStatusCode Status, JsonElement Body)> Post(WebApplicationFactory<Program> app, string path, object body)
    {
        var response = await app.CreateClient().PostAsJsonAsync(path, body, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        return (response.StatusCode, text.Length == 0 ? default : JsonDocument.Parse(text).RootElement.Clone());
    }

    private static async Task<Guid> StartChallenge(WebApplicationFactory<Program> app, string email, string? deviceToken = null)
    {
        var (status, body) = await Post(app, "/auth/token", new { email, password = Password, deviceToken });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("mfa_required", body.GetProperty("status").GetString());
        return body.GetProperty("challengeId").GetGuid();
    }

    private static Task<(HttpStatusCode, JsonElement)> Verify(WebApplicationFactory<Program> app, Guid challengeId, string code, bool trustDevice = false) =>
        Post(app, "/auth/mfa/verify", new { challengeId, code, trustDevice });

    private int CodesSentTo(string email) => fixture.Email.Invocations.ToArray()
        .Count(i => i.Method.Name == nameof(IEmailClient.SendMfaCodeAsync) && (string?)i.Arguments[0] == email);

    private async Task<T> Db<T>(Func<AppDbContext, Task<T>> query)
    {
        using var scope = fixture.Services.CreateScope();
        return await query(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }

    private Task<int> SessionCount(string email) =>
        Db(db => db.UserSessions.CountAsync(s => db.Users.Any(u => u.Id == s.UserId && u.Email == email), Ct));

    [Fact]
    public async Task UntrustedSignIn_EmailsExactlyOneCode_AndGivesNoTokenOrSession()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);

        var (status, body) = await Post(app, "/auth/token", new { email, password = Password });

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("mfa_required", body.GetProperty("status").GetString());
        Assert.False(body.TryGetProperty("accessToken", out _));
        Assert.Equal(1, CodesSentTo(email));
        Assert.Matches("^[ABCDEFGHJKMNPQRSTUVWXYZ23456789]{8}$", fixture.LastCodeSentTo(email));
        Assert.Equal(0, await SessionCount(email));
    }

    [Fact]
    public async Task RightCode_InAnyCase_ReturnsWorkingToken_AndOneSession_AndCannotBeReused()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);
        var challengeId = await StartChallenge(app, email);
        var code = fixture.LastCodeSentTo(email).ToLowerInvariant();

        var (status, body) = await Verify(app, challengeId, $" {code} ");

        Assert.Equal(HttpStatusCode.OK, status);
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", body.GetProperty("accessToken").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/me", Ct)).StatusCode);
        Assert.Equal(1, await SessionCount(email));
        Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(app, challengeId, code)).Item1);
    }

    [Fact]
    public async Task FifthWrongCode_KillsTheChallenge()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);
        var challengeId = await StartChallenge(app, email);

        for (var i = 0; i < 4; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(app, challengeId, "WRONGCDE")).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Verify(app, challengeId, fixture.LastCodeSentTo(email))).Item1); // 4 wrong is still fine

        var second = await StartChallenge(app, email);
        for (var i = 0; i < 5; i++)
            await Verify(app, second, "WRONGCDE");
        Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(app, second, fixture.LastCodeSentTo(email))).Item1);
    }

    [Fact]
    public async Task Code_ExpiresAfterTenMinutes()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);
        var challengeId = await StartChallenge(app, email);

        _clock.Advance(Mfa.CodeLifetime);

        Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(app, challengeId, fixture.LastCodeSentTo(email))).Item1);
        Assert.Equal(0, await SessionCount(email));
    }

    [Fact]
    public async Task Resend_ReplacesTheCode_WithCooldownAndLimit()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);
        var challengeId = await StartChallenge(app, email);
        var firstCode = fixture.LastCodeSentTo(email);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(app, "/auth/mfa/resend", new { challengeId })).Status);
        for (var sent = 1; sent < Mfa.MaxCodesSent; sent++)
        {
            _clock.Advance(Mfa.ResendCooldown);
            Assert.Equal(HttpStatusCode.NoContent, (await Post(app, "/auth/mfa/resend", new { challengeId })).Status);
        }
        _clock.Advance(Mfa.ResendCooldown);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await Post(app, "/auth/mfa/resend", new { challengeId })).Status);
        Assert.Equal(Mfa.MaxCodesSent, CodesSentTo(email));

        if (firstCode != fixture.LastCodeSentTo(email)) // 1 in 31^8 they match
            Assert.Equal(HttpStatusCode.Unauthorized, (await Verify(app, challengeId, firstCode)).Item1);
        Assert.Equal(HttpStatusCode.OK, (await Verify(app, challengeId, fixture.LastCodeSentTo(email))).Item1);
    }

    [Fact]
    public async Task CodeEmailFails_Returns503_WithNoChallengeOrSession()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);
        fixture.Email.Setup(e => e.SendMfaCodeAsync(email, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new HttpRequestException("EmailAPI is down"));

        var (status, _) = await Post(app, "/auth/token", new { email, password = Password });

        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal(0, await SessionCount(email));
        Assert.Equal(0, await Db(db => db.MfaChallenges.CountAsync(c => db.Users.Any(u => u.Id == c.UserId && u.Email == email), Ct)));
    }

    [Fact]
    public async Task TrustedDevice_SkipsMfa_ForThirtyDays_ForThatUserOnly()
    {
        using var app = App();
        var (email, other) = (NewEmail(), NewEmail());
        await fixture.Register(email);
        await fixture.Register(other);

        var verified = await fixture.SignIn(email, trustDevice: true, app);
        var deviceToken = verified.GetProperty("deviceToken").GetString()!;
        Assert.Equal(_clock.GetUtcNow() + Mfa.DeviceLifetime, verified.GetProperty("deviceExpiresAt").GetDateTimeOffset());

        var codesBefore = CodesSentTo(email);
        var (status, body) = await Post(app, "/auth/token", new { email, password = Password, deviceToken });
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.False(string.IsNullOrEmpty(body.GetProperty("accessToken").GetString()));
        Assert.Equal(codesBefore, CodesSentTo(email));

        await StartChallenge(app, other, deviceToken);           // another user's device
        await StartChallenge(app, email, Mfa.NewDeviceToken());  // unknown device
        _clock.Advance(Mfa.DeviceLifetime);
        await StartChallenge(app, email, deviceToken);           // expired device
    }

    [Fact]
    public async Task CodeAndDeviceSecret_AreNeverStoredOrLoggedInPlainText()
    {
        using var app = App();
        var email = NewEmail();
        await fixture.Register(email);

        var deviceToken = (await fixture.SignIn(email, trustDevice: true, app)).GetProperty("deviceToken").GetString()!;
        var code = fixture.LastCodeSentTo(email);

        var challenge = await Db(db => db.MfaChallenges.SingleAsync(c => db.Users.Any(u => u.Id == c.UserId && u.Email == email), Ct));
        var device = await Db(db => db.TrustedDevices.SingleAsync(d => db.Users.Any(u => u.Id == d.UserId && u.Email == email), Ct));
        Assert.DoesNotContain(code, challenge.CodeHash, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(deviceToken, device.TokenHash);
        Assert.Equal(Mfa.HashDeviceToken(deviceToken), device.TokenHash);
        Assert.NotEmpty(_logs.Lines);
        Assert.DoesNotContain(_logs.Lines, l => l.Contains(code, StringComparison.OrdinalIgnoreCase) || l.Contains(deviceToken));
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class LogCapture : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");
        public void Dispose() { }
    }
}
