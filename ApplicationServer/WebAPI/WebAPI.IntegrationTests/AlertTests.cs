using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LoggingService;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace WebAPI.IntegrationTests;

public class AlertTests(PostgresFixture fixture)
{
    [Fact]
    public async Task An_unhandled_exception_returns_a_generic_500_and_raises_an_alert()
    {
        var ct = TestContext.Current.CancellationToken;
        var emailApi = new StubEmailApi();
        // Nothing listens on port 1: the same as Postgres being stopped, without breaking the shared container.
        using var app = fixture.WithWebHostBuilder(b => b
            .UseSetting("ConnectionStrings:Default", "Host=127.0.0.1;Port=1;Database=x;Username=x;Password=x")
            .UseSetting("Alerts:EmailApiBaseUrl", "http://email.test")
            .ConfigureTestServices(s => s.AddHttpClient(AlertsExtensions.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => emailApi)));

        var response = await fixture.Register("pat@example.com", app);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain("127.0.0.1", await response.Content.ReadAsStringAsync(ct));

        // EF Core may log its own error first: wait for the exception handler's.
        var alert = await emailApi.UnhandledException.Task.WaitAsync(TimeSpan.FromSeconds(10), ct);
        Assert.Equal("WebAPI", alert.GetProperty("app").GetString());
        Assert.All(emailApi.Bodies, body =>
        {
            Assert.DoesNotContain("pat@example.com", body);
            Assert.DoesNotContain("127.0.0.1", body);
        });
    }

    private sealed class StubEmailApi : HttpMessageHandler
    {
        public ConcurrentQueue<string> Bodies { get; } = new();
        public TaskCompletionSource<JsonElement> UnhandledException { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Bodies.Enqueue(await request.Content!.ReadAsStringAsync(ct));
            var alert = await request.Content!.ReadFromJsonAsync<JsonElement>(ct);
            if (alert.GetProperty("category").GetString()!.EndsWith("ExceptionHandlerMiddleware"))
                UnhandledException.TrySetResult(alert);
            return new HttpResponseMessage(HttpStatusCode.NoContent);
        }
    }
}
