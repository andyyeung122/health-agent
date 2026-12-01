using System.Net;
using System.Text.Json;

namespace WebAPI.IntegrationTests;

public class BillsEndpointTests(PostgresFixture fixture)
{
    [Fact]
    public async Task GetBills_ReturnsSeededBills_NewestServiceDateFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, _, _) = await fixture.CreateSignedInClient();
        var response = await client.GetAsync("/bills", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var bills = json.RootElement.EnumerateArray().ToList();

        Assert.Equal([3, 4, 1, 2], bills.Select(b => b.GetProperty("id").GetInt32()));
        Assert.Equal(["2026-11-05", "2026-10-21", "2026-10-02", "2026-09-14"],
            bills.Select(b => b.GetProperty("serviceDate").GetString()));
        Assert.Equal(["uploaded", "reviewing", "negotiating", "resolved"],
            bills.Select(b => b.GetProperty("status").GetString()));
    }

    [Fact]
    public async Task GetBills_SavedAmountIsNull_WhenNoSavingsFound()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, _, _) = await fixture.CreateSignedInClient();
        using var json = JsonDocument.Parse(await client.GetStringAsync("/bills", ct));
        var byId = json.RootElement.EnumerateArray().ToDictionary(b => b.GetProperty("id").GetInt32());

        Assert.Equal(JsonValueKind.Null, byId[3].GetProperty("savedAmount").ValueKind);
        Assert.Equal(612.50m, byId[1].GetProperty("savedAmount").GetDecimal());
        Assert.Equal(1840.00m, byId[1].GetProperty("billedAmount").GetDecimal());
        Assert.Equal("Northgate Imaging", byId[1].GetProperty("providerName").GetString());
        Assert.Equal("MRI, left knee", byId[1].GetProperty("description").GetString());
    }
}
