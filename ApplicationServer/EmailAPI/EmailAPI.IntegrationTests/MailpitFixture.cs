using System.Net.Http.Json;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

[assembly: AssemblyFixture(typeof(EmailAPI.IntegrationTests.MailpitFixture))]

namespace EmailAPI.IntegrationTests;

// One real Mailpit (SMTP sink + HTTP API) for the whole run; EmailAPI under test sends to it.
public sealed class MailpitFixture : WebApplicationFactory<Program>, IAsyncLifetime
{
    private const int SmtpPort = 1025, HttpPort = 8025;
    public const string AlertsTo = "alerts@health-agent.local";

    private readonly IContainer _mailpit = new ContainerBuilder("axllent/mailpit:v1.34.1")
        .WithPortBinding(SmtpPort, true)
        .WithPortBinding(HttpPort, true)
        .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(r => r.ForPort(HttpPort).ForPath("/readyz")))
        .Build();

    public HttpClient Mailpit { get; } = new();

    public async ValueTask InitializeAsync()
    {
        await _mailpit.StartAsync();
        Mailpit.BaseAddress = new Uri($"http://{_mailpit.Hostname}:{_mailpit.GetMappedPublicPort(HttpPort)}");
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder
        .UseSetting("Smtp:Host", _mailpit.Hostname)
        .UseSetting("Smtp:Port", _mailpit.GetMappedPublicPort(SmtpPort).ToString())
        .UseSetting("Smtp:UseTls", "false")
        .UseSetting("Alerts:To:0", AlertsTo)
        .UseSetting("Alerts:EmailApiBaseUrl", ""); // off: Development config points at localhost:5300

    // Messages Mailpit received for one recipient (tests use a unique address each).
    public async Task<List<MailpitMessage>> MessagesTo(string address, CancellationToken ct)
    {
        var page = await Mailpit.GetFromJsonAsync<MailpitPage>($"/api/v1/search?query=to:{Uri.EscapeDataString(address)}", ct);
        return page!.Messages;
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        await _mailpit.DisposeAsync();
        Mailpit.Dispose();
    }
}

public record MailpitPage(List<MailpitMessage> Messages);
public record MailpitMessage(string Subject, List<MailpitAddress> To, MailpitAddress From);
public record MailpitAddress(string Name, string Address);
