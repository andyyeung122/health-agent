using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace EmailAPI.IntegrationTests;

public class AlertEmailTests(MailpitFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Alert_IsDelivered_OnlyToTheConfiguredRecipient()
    {
        var stranger = $"stranger-{Guid.NewGuid():N}@example.com";

        var response = await fixture.CreateClient().PostAsJsonAsync("/emails/alert", new
        {
            to = stranger, // not part of the contract: ignored
            app = "WebAPI", environment = "Production", instance = "host1", level = "Error", category = "WebAPI.Probe",
            eventId = 0, template = "Probe failed.", exceptions = "System.TimeoutException\n", traceId = (string?)null,
            occurredAt = DateTimeOffset.UtcNow, suppressed = 0,
        }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var message = Assert.Single(await fixture.MessagesTo(MailpitFixture.AlertsTo, Ct),
            m => m.Subject == "[Health Agent alert] WebAPI Error in Production: System.TimeoutException");
        Assert.Equal(MailpitFixture.AlertsTo, Assert.Single(message.To).Address);
        Assert.Empty(await fixture.MessagesTo(stranger, Ct));
    }

    [Fact]
    public void App_RefusesToStart_WithoutAlertRecipients()
    {
        using var factory = fixture.WithWebHostBuilder(b => b.UseSetting("Alerts:To:0", ""));

        var ex = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Alerts:To", ex.ToString());
    }
}
