using System.Net;
using System.Text;

namespace HealthPortal.UnitTests;

public class ApiClientTests
{
    // A bill exactly as the WebAPI's GET /bills returns it.
    private const string ApiJson = """
        [{"id":3,"providerName":"Brookfield Family Clinic","description":"Annual physical and lab work","serviceDate":"2026-11-05","billedAmount":420.00,"savedAmount":null,"status":"uploaded"},
         {"id":1,"providerName":"Northgate Imaging","description":"MRI, left knee","serviceDate":"2026-10-02","billedAmount":1840.00,"savedAmount":612.50,"status":"negotiating"}]
        """;

    [Fact]
    public async Task GetBillsAsync_ParsesTheWebApiJsonContract()
    {
        var handler = new StubHandler(HttpStatusCode.OK, ApiJson);
        var client = new ApiClient(new HttpClient(handler) { BaseAddress = new Uri("http://api.test") });

        var bills = await client.GetBillsAsync(TestContext.Current.CancellationToken);

        BillDto[] expected =
        [
            new(3, "Brookfield Family Clinic", "Annual physical and lab work", new DateOnly(2026, 11, 5), 420.00m, null, BillStatus.Uploaded),
            new(1, "Northgate Imaging", "MRI, left knee", new DateOnly(2026, 10, 2), 1840.00m, 612.50m, BillStatus.Negotiating),
        ];
        Assert.Equal(new Uri("http://api.test/bills"), handler.RequestedUri);
        Assert.Equal(expected, bills);
    }

    [Fact]
    public async Task GetBillsAsync_ThrowsHttpRequestException_OnServerError()
    {
        var client = new ApiClient(new HttpClient(new StubHandler(HttpStatusCode.InternalServerError, "")) { BaseAddress = new Uri("http://api.test") });

        await Assert.ThrowsAsync<HttpRequestException>(() => client.GetBillsAsync(TestContext.Current.CancellationToken));
    }

    private sealed class StubHandler(HttpStatusCode status, string body) : HttpMessageHandler
    {
        public Uri? RequestedUri { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            RequestedUri = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") });
        }
    }
}
