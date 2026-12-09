using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;

namespace EmailAPI.IntegrationTests;

public class WelcomeEmailTests(MailpitFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Welcome_IsDelivered_ToMailpit_Once()
    {
        var to = $"user-{Guid.NewGuid():N}@example.com";

        var response = await fixture.CreateClient().PostAsJsonAsync("/emails/welcome", new { to }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var message = Assert.Single(await fixture.MessagesTo(to, Ct));
        Assert.Equal("Welcome to Health Agent", message.Subject);
        Assert.Equal(to, Assert.Single(message.To).Address);
    }

    [Fact]
    public async Task Welcome_Returns502_WhenSmtpServerIsDown()
    {
        // Nothing listens on port 1: the same as Mailpit being stopped, without breaking the shared container.
        using var down = fixture.WithWebHostBuilder(b => b.UseSetting("Smtp:Port", "1"));

        var response = await down.CreateClient().PostAsJsonAsync("/emails/welcome", new { to = "down@example.com" }, Ct);

        Assert.Equal(HttpStatusCode.BadGateway, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.DoesNotContain("refused", body, StringComparison.OrdinalIgnoreCase); // no server details leaked
        Assert.DoesNotContain(":1", body);
    }

    [Fact]
    public async Task InvalidAddress_Returns400_ThroughTheRealPipeline()
    {
        var response = await fixture.CreateClient().PostAsJsonAsync("/emails/welcome", new { to = "Bob <bob@example.com>" }, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
