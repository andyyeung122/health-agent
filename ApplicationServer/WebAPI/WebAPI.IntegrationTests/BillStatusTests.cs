using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using WebAPI.Models;

namespace WebAPI.IntegrationTests;

// Development config (the test default) turns Bills:DemoControls on.
public class BillStatusTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> Move(HttpClient client, int bill, string json) =>
        client.PatchAsync($"/bills/{bill}/status", new StringContent(json, Encoding.UTF8, "application/json"), Ct);

    private static Task<JsonElement> Detail(HttpClient client, int bill) =>
        client.GetFromJsonAsync<JsonElement>($"/bills/{bill}", Ct);

    private async Task<(HttpClient Client, int Bill)> BillIn(BillStatus status, decimal? saved = null)
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        return (client, await fixture.AddBill(email, new DateOnly(2026, 10, 2), savedAmount: saved, status: status)); // billed 1840.00
    }

    [Fact]
    public async Task StepByStep_ToResolved_WithSavings()
    {
        var (client, bill) = await BillIn(BillStatus.Uploaded);

        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, bill, """{"status":"reviewing"}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, bill, """{"status":"negotiating","savedAmount":100}""")).StatusCode);
        Assert.Equal(100m, (await Detail(client, bill)).GetProperty("savedAmount").GetDecimal());
        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, bill, """{"status":"resolved","savedAmount":612.50}""")).StatusCode);

        var detail = await Detail(client, bill);
        Assert.Equal("resolved", detail.GetProperty("status").GetString());
        Assert.Equal(612.50m, detail.GetProperty("savedAmount").GetDecimal());
        Assert.True(detail.GetProperty("demoControls").GetBoolean());
    }

    [Fact]
    public async Task Negotiating_WithoutSavings_KeepsNone()
    {
        var (client, bill) = await BillIn(BillStatus.Reviewing);

        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, bill, """{"status":"negotiating"}""")).StatusCode);
        Assert.Equal(JsonValueKind.Null, (await Detail(client, bill)).GetProperty("savedAmount").ValueKind);
    }

    [Theory]
    [InlineData(BillStatus.Uploaded, "negotiating")] // skipping
    [InlineData(BillStatus.Uploaded, "uploaded")]    // staying
    [InlineData(BillStatus.Reviewing, "uploaded")]   // going back
    [InlineData(BillStatus.Negotiating, "reviewing")]
    [InlineData(BillStatus.Resolved, "resolved")]    // a resolved bill never changes
    [InlineData(BillStatus.Resolved, "negotiating")]
    public async Task OnlyTheNextStep_OtherwiseIs409_AndUnchanged(BillStatus from, string to)
    {
        var (client, bill) = await BillIn(from, from == BillStatus.Resolved ? 50m : null);
        var before = await client.GetStringAsync($"/bills/{bill}", Ct);

        var response = await Move(client, bill, $$"""{"status":"{{to}}","savedAmount":10}""");

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(before, await client.GetStringAsync($"/bills/{bill}", Ct));
    }

    [Theory]
    [InlineData(BillStatus.Uploaded, """{"status":"reviewing","savedAmount":10}""")]    // no savings while reviewing
    [InlineData(BillStatus.Negotiating, """{"status":"resolved"}""")]                   // resolved needs the savings
    [InlineData(BillStatus.Negotiating, """{"status":"resolved","savedAmount":1840.01}""")] // more than billed
    [InlineData(BillStatus.Negotiating, """{"status":"resolved","savedAmount":-1}""")]
    [InlineData(BillStatus.Negotiating, """{"status":"resolved","savedAmount":10.005}""")]
    [InlineData(BillStatus.Reviewing, """{"status":"negotiating","savedAmount":2000}""")]
    [InlineData(BillStatus.Uploaded, """{"status":"paid"}""")]
    [InlineData(BillStatus.Uploaded, """{}""")]
    public async Task SavingsAndStatusRules_Are400_AndUnchanged(BillStatus from, string json)
    {
        var (client, bill) = await BillIn(from);
        var before = await client.GetStringAsync($"/bills/{bill}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, (await Move(client, bill, json)).StatusCode);
        Assert.Equal(before, await client.GetStringAsync($"/bills/{bill}", Ct));
    }

    [Fact]
    public async Task SavingsEqualToTheBill_AreAllowed()
    {
        var (client, bill) = await BillIn(BillStatus.Negotiating);

        Assert.Equal(HttpStatusCode.NoContent, (await Move(client, bill, """{"status":"resolved","savedAmount":1840.00}""")).StatusCode);
    }

    [Fact]
    public async Task TwoMovesAtOnce_OneWins()
    {
        var (client, bill) = await BillIn(BillStatus.Uploaded);

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Move(client, bill, """{"status":"reviewing"}""")));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.NoContent));
        Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
        Assert.Equal("reviewing", (await Detail(client, bill)).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData("false")]
    [InlineData("")]
    [InlineData("yes")]
    public async Task DemoControlsOff_Is404_AndUnchanged(string setting)
    {
        var (_, email, token) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2));
        using var app = fixture.WithWebHostBuilder(b => b.UseSetting("Bills:DemoControls", setting));
        var client = app.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        Assert.Equal(HttpStatusCode.NotFound, (await Move(client, bill, """{"status":"reviewing"}""")).StatusCode);
        var detail = await Detail(client, bill);
        Assert.Equal("uploaded", detail.GetProperty("status").GetString());
        Assert.False(detail.GetProperty("demoControls").GetBoolean());
    }
}
