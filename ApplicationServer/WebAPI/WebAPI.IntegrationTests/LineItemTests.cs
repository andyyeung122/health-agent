using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using WebAPI.Models;

namespace WebAPI.IntegrationTests;

public class LineItemTests(PostgresFixture fixture)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> Add(HttpClient client, int bill, object item) =>
        client.PostAsJsonAsync($"/bills/{bill}/line-items", item, Ct);

    private static async Task<JsonElement[]> Items(HttpClient client, int bill) =>
        [.. (await client.GetFromJsonAsync<JsonElement>($"/bills/{bill}", Ct)).GetProperty("lineItems").EnumerateArray()];

    [Fact]
    public async Task Add_ShowsInDetail_InOrder_ThenRemove()
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2));

        var first = await Add(client, bill, new { description = "  MRI, left knee  ", amount = 1500.00m });
        var second = await Add(client, bill, new { description = "Radiologist reading", amount = 340.10m });

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        var firstId = (await first.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetInt32();
        var items = await Items(client, bill);
        Assert.Equal(["MRI, left knee", "Radiologist reading"], items.Select(i => i.GetProperty("description").GetString()));
        Assert.Equal([1500.00m, 340.10m], items.Select(i => i.GetProperty("amount").GetDecimal()));
        Assert.Equal(firstId, items[0].GetProperty("id").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/bills/{bill}/line-items/{firstId}", Ct)).StatusCode);
        Assert.Equal(["Radiologist reading"], (await Items(client, bill)).Select(i => i.GetProperty("description").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/bills/{bill}/line-items/{firstId}", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("""{"description":"","amount":10}""", "description")]
    [InlineData("""{"description":"   ","amount":10}""", "description")]
    [InlineData("""{"amount":10}""", "description")]
    [InlineData("""{"description":"MRI","amount":0}""", "amount")]
    [InlineData("""{"description":"MRI","amount":-5}""", "amount")]
    [InlineData("""{"description":"MRI","amount":12.345}""", "amount")]
    [InlineData("""{"description":"MRI","amount":100000000}""", "amount")]
    [InlineData("""{"description":"MRI"}""", "amount")]
    public async Task EachFieldRule_Is400(string json, string field)
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2));

        var response = await client.PostAsync($"/bills/{bill}/line-items", new StringContent(json, Encoding.UTF8, "application/json"), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var errors = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("errors");
        Assert.Equal([field], errors.EnumerateObject().Select(e => e.Name));
        Assert.Empty(await Items(client, bill));
    }

    [Fact]
    public async Task DescriptionOver500Characters_Is400()
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2));

        Assert.Equal(HttpStatusCode.BadRequest, (await Add(client, bill, new { description = new string('a', 501), amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Add(client, bill, new { description = new string('a', 500), amount = 1 })).StatusCode);
    }

    [Theory]
    [InlineData(BillStatus.Reviewing)]
    [InlineData(BillStatus.Negotiating)]
    [InlineData(BillStatus.Resolved)]
    public async Task PastUploaded_AddAndRemove_Are409(BillStatus status)
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2), lineItems: 1, savedAmount: status == BillStatus.Resolved ? 10m : null, status: status);
        var item = (await Items(client, bill))[0].GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.Conflict, (await Add(client, bill, new { description = "MRI", amount = 1 })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.DeleteAsync($"/bills/{bill}/line-items/{item}", Ct)).StatusCode);
        Assert.Single(await Items(client, bill));
    }

    [Fact]
    public async Task The101stItem_Is400()
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2), lineItems: 100);

        var response = await Add(client, bill, new { description = "One more", amount = 1 });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(100, (await Items(client, bill)).Length);
    }

    [Fact]
    public async Task TwoAddsAtOnce_At99_OnlyOneFits()
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var bill = await fixture.AddBill(email, new DateOnly(2026, 10, 2), lineItems: 99);

        var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i => Add(client, bill, new { description = $"Race {i}", amount = 1 })));

        Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
        Assert.Equal(3, answers.Count(a => a.StatusCode == HttpStatusCode.BadRequest));
        Assert.Equal(100, (await Items(client, bill)).Length);
    }

    [Fact]
    public async Task AnItemOfAnotherOfMyBills_Is404()
    {
        var (client, email, _) = await fixture.CreateSignedInClient();
        var one = await fixture.AddBill(email, new DateOnly(2026, 10, 2), lineItems: 1);
        var other = await fixture.AddBill(email, new DateOnly(2026, 10, 3));
        var item = (await Items(client, one))[0].GetProperty("id").GetInt32();

        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/bills/{other}/line-items/{item}", Ct)).StatusCode);
        Assert.Single(await Items(client, one));
    }
}
