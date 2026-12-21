using System.Net;
using System.Text.Json;
using System.Threading.Channels;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace LoggingService.UnitTests;

// Through a real host built by AddAlerts(), with the alert HttpClient's handler swapped for a stub.
public class AlertSenderTests : IAsyncLifetime
{
    private readonly StubEmailApi _emailApi = new();
    private readonly WarningCatcher _warnings = new();
    private IHost _host = null!;
    private ILogger _logger = null!;

    public async ValueTask InitializeAsync()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new() { ApplicationName = "WebAPI", EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection([new("Alerts:EmailApiBaseUrl", "http://email.test")]);
        builder.AddAlerts();
        builder.Services.AddHttpClient(AlertsExtensions.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => _emailApi);
        builder.Logging.AddProvider(_warnings);
        _host = builder.Build();
        await _host.StartAsync(TestContext.Current.CancellationToken);
        _logger = _host.Services.GetRequiredService<ILoggerFactory>().CreateLogger("WebAPI.Controllers.BillsController");
    }

    public async ValueTask DisposeAsync()
    {
        await _host.StopAsync(TestContext.Current.CancellationToken);
        _host.Dispose();
    }

    [Fact]
    public async Task An_error_is_posted_to_emails_alert_with_the_contract_field_names()
    {
        _logger.LogError(new TimeoutException(), "Bills could not be loaded.");

        var post = await _emailApi.NextPost();
        Assert.Equal("http://email.test/emails/alert", post.Url);
        using var json = JsonDocument.Parse(post.Body);
        var fields = json.RootElement.EnumerateObject().Select(p => p.Name).Order();
        Assert.Equal(["app", "category", "environment", "eventId", "exceptions", "instance", "level", "occurredAt",
            "suppressed", "template", "traceId"], fields);
        Assert.Equal("WebAPI", json.RootElement.GetProperty("app").GetString());
        Assert.Equal("Bills could not be loaded.", json.RootElement.GetProperty("template").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_failed_send_logs_a_warning_and_raises_no_alert_of_its_own(bool timeout)
    {
        _emailApi.Fail = timeout ? new TaskCanceledException("timed out", new TimeoutException()) : null;
        _emailApi.Status = HttpStatusCode.InternalServerError;

        _logger.LogError("First failure.");
        await _emailApi.NextPost();
        await _warnings.Next();

        _emailApi.Fail = null;
        _emailApi.Status = HttpStatusCode.NoContent;
        _logger.LogError("Second failure.");

        var post = await _emailApi.NextPost();
        Assert.Contains("Second failure.", post.Body); // nothing about the failed send came in between
        Assert.Equal(2, _emailApi.Posts);
    }

    // Seen live: the app failed to start (port in use), so its services were disposed while an alert was being sent.
    [Fact]
    public async Task Services_disposed_during_shutdown_do_not_fail_the_background_service()
    {
        var queue = new AlertQueue();
        var factory = new DisposedDuringShutdown();
        using var sender = new AlertSender(queue, new AlertThrottle(TimeProvider.System, TimeSpan.FromMinutes(15), 10),
            factory, NullLogger<AlertSender>.Instance);
        factory.Stop = () => _ = sender.StopAsync(CancellationToken.None);
        await sender.StartAsync(TestContext.Current.CancellationToken);

        queue.Write(new Alert("WebAPI", "Production", "host", "Error", "Cat", 0, "Broke", "", null, DateTimeOffset.UnixEpoch));

        await sender.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
    }

    private sealed class DisposedDuringShutdown : IHttpClientFactory
    {
        public Action Stop = null!;

        public HttpClient CreateClient(string name)
        {
            Stop();
            throw new ObjectDisposedException("IServiceProvider");
        }
    }

    private sealed class StubEmailApi : HttpMessageHandler
    {
        private readonly Channel<(string Url, string Body)> _posts = Channel.CreateUnbounded<(string, string)>();
        public HttpStatusCode Status { get; set; } = HttpStatusCode.NoContent;
        public Exception? Fail { get; set; }
        public int Posts;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Posts);
            await _posts.Writer.WriteAsync((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(ct)), ct);
            if (Fail is not null) throw Fail;
            return new HttpResponseMessage(Status);
        }

        public async Task<(string Url, string Body)> NextPost()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            return await _posts.Reader.ReadAsync(timeout.Token);
        }
    }

    // Signals each Warning the library logs about itself.
    private sealed class WarningCatcher : ILoggerProvider, ILogger
    {
        private readonly Channel<string> _warnings = Channel.CreateUnbounded<string>();
        public ILogger CreateLogger(string categoryName) => categoryName.StartsWith("LoggingService") ? this : NullLogger;
        public void Dispose() { }
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Warning;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) _warnings.Writer.TryWrite(formatter(state, exception));
        }

        public async Task Next()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            await _warnings.Reader.ReadAsync(timeout.Token);
        }

        private static readonly ILogger NullLogger = Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance;
    }
}
