using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;

namespace WebAPI.IntegrationTests;

public class OpenApiTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Development_ServesDocument_WithEndpointsAndBearerScheme()
    {
        var response = await fixture.CreateClient().GetAsync("/openapi/v1.json", Ct); // the fixture runs as Development

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        var paths = doc.RootElement.GetProperty("paths").EnumerateObject().Select(p => p.Name).ToList();
        Assert.All(["/bills", "/me", "/auth/register", "/auth/token", "/auth/sign-out"], p => Assert.Contains(p, paths));

        var bearer = doc.RootElement.GetProperty("components").GetProperty("securitySchemes").GetProperty("Bearer");
        Assert.Equal("http", bearer.GetProperty("type").GetString());
        Assert.Equal("bearer", bearer.GetProperty("scheme").GetString());
    }

    [Fact]
    public async Task Production_DoesNotServeDocument()
    {
        using var production = fixture.WithWebHostBuilder(b => b.UseEnvironment("Production"));

        var response = await production.CreateClient().GetAsync("/openapi/v1.json", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
