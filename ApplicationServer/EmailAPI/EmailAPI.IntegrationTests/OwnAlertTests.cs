using System.Net;
using System.Net.Http.Json;
using System.Threading.Channels;
using LoggingService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace EmailAPI.IntegrationTests;

// EmailAPI posts its own errors to its own /emails/alert (spec/SPEC-logging.md, decision 3).
public class OwnAlertTests(MailpitFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    private readonly Channel<string> _posts = Channel.CreateUnbounded<string>();

    private WebApplicationFactory<Program> AppThatAlertsItself(Action<IWebHostBuilder> configure)
    {
        WebApplicationFactory<Program> app = null!;
        app = fixture.WithWebHostBuilder(b =>
        {
            b.UseSetting("Alerts:EmailApiBaseUrl", "http://localhost")
                .ConfigureTestServices(s => s.AddHttpClient(AlertsExtensions.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => new RecordingHandler(app.Server.CreateHandler(), _posts.Writer)));
            configure(b);
        });
        return app;
    }

    private async Task<string> NextPost() => await _posts.Reader.ReadAsync(Ct).AsTask().WaitAsync(TimeSpan.FromSeconds(10), Ct);

    [Fact]
    public async Task An_unhandled_exception_is_emailed_through_its_own_endpoint()
    {
        using var app = AppThatAlertsItself(b => b.ConfigureTestServices(s => s.AddSingleton<IEmailSender, SenderWithABug>()));

        var response = await app.CreateClient().PostAsJsonAsync("/emails/welcome", new { to = SenderWithABug.Trigger }, Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.DoesNotContain(SenderWithABug.Trigger, await response.Content.ReadAsStringAsync(Ct));
        await NextPost(); // recorded after EmailAPI answered it, so the email is already in Mailpit
        Assert.Single(await fixture.MessagesTo(MailpitFixture.AlertsTo, Ct),
            m => m.Subject == "[Health Agent alert] EmailAPI Error in Development: System.InvalidOperationException");
    }

    [Fact]
    public async Task With_smtp_down_a_failed_alert_does_not_loop()
    {
        using var app = AppThatAlertsItself(b => b.UseSetting("Smtp:Port", "1"));

        var response = await app.CreateClient().PostAsJsonAsync("/emails/welcome", new { to = "down@example.com" }, Ct);
        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        await NextPost(); // the alert about it, which failed too and logged the same error again

        // Alerts are sent in order: if that second error had been posted, it would come before this one.
        app.Services.GetRequiredService<ILoggerFactory>().CreateLogger("Marker").LogError("Marker.");
        Assert.Contains("Marker.", await NextPost());
    }

    private sealed class SenderWithABug(IOptions<SmtpOptions> smtp) : IEmailSender
    {
        public const string Trigger = "bug@example.com";

        public Task SendAsync(EmailMessage message, CancellationToken ct) => message.To == Trigger
            ? throw new InvalidOperationException($"bug while sending to {Trigger}")
            : new SmtpEmailSender(smtp).SendAsync(message, ct);
    }

    private sealed class RecordingHandler(HttpMessageHandler inner, ChannelWriter<string> posts) : DelegatingHandler(inner)
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = await request.Content!.ReadAsStringAsync(ct);
            var response = await base.SendAsync(request, ct);
            posts.TryWrite(body);
            return response;
        }
    }
}
