using System.Net;
using System.Net.Http.Json;

namespace EmailAPI.IntegrationTests;

public class MfaCodeEmailTests(MailpitFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task MfaCode_IsDelivered_ToMailpit_Once()
    {
        var to = $"user-{Guid.NewGuid():N}@example.com";

        var response = await fixture.CreateClient().PostAsJsonAsync("/emails/mfa-code", new { to, code = "AB3D5FGH" }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var message = Assert.Single(await fixture.MessagesTo(to, Ct));
        Assert.Equal("Your Health Agent sign-in code", message.Subject);
    }
}
