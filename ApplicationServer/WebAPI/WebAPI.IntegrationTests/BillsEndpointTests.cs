using System.Net;
using System.Text.Json;

namespace WebAPI.IntegrationTests;

public class BillsEndpointTests(PostgresFixture fixture)
{
    [Fact]
    public async Task GetBills_NewUser_GetsNone()
    {
        var (client, _, _) = await fixture.CreateSignedInClient();

        Assert.Equal("[]", await client.GetStringAsync("/bills", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task GetBills_ReturnsOnlyMyBills_NewestServiceDateFirst()
    {
        var ct = TestContext.Current.CancellationToken;
        var (client, email, _) = await fixture.CreateSignedInClient();
        var (_, otherEmail, _) = await fixture.CreateSignedInClient();
        var older = await fixture.AddBill(email, new DateOnly(2026, 9, 14), savedAmount: 612.50m);
        var newer = await fixture.AddBill(email, new DateOnly(2026, 11, 5));
        await fixture.AddBill(otherEmail, new DateOnly(2026, 10, 1));

        var response = await client.GetAsync("/bills", ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var bills = json.RootElement.EnumerateArray().ToList();
        Assert.Equal([newer, older], bills.Select(b => b.GetProperty("id").GetInt32()));
        Assert.Equal(JsonValueKind.Null, bills[0].GetProperty("savedAmount").ValueKind);
        var bill = bills[1];
        Assert.Equal("Northgate Imaging", bill.GetProperty("providerName").GetString());
        Assert.Equal("MRI, left knee", bill.GetProperty("description").GetString());
        Assert.Equal("2026-09-14", bill.GetProperty("serviceDate").GetString());
        Assert.Equal(1840.00m, bill.GetProperty("billedAmount").GetDecimal());
        Assert.Equal(612.50m, bill.GetProperty("savedAmount").GetDecimal());
        Assert.Equal("uploaded", bill.GetProperty("status").GetString());
        // Only the dashboard's fields: nothing about the stored file.
        Assert.Equal(["id", "providerName", "description", "serviceDate", "billedAmount", "savedAmount", "status"],
            bill.EnumerateObject().Select(p => p.Name));
    }
}
