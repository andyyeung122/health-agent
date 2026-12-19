using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;

namespace LoggingService.UnitTests;

public class AlertLoggerTests
{
    private readonly AlertQueue _queue = new();
    private readonly ILogger _logger;

    public AlertLoggerTests()
    {
        var env = new HostingEnvironment { ApplicationName = "WebAPI", EnvironmentName = "Production" };
        var factory = LoggerFactory.Create(b => b
            .SetMinimumLevel(LogLevel.Trace)
            .AddProvider(new AlertLoggerProvider(_queue, env, TimeProvider.System)));
        _logger = factory.CreateLogger("WebAPI.Controllers.AuthController");
    }

    private List<Alert> Queued()
    {
        var alerts = new List<Alert>();
        while (_queue.Reader.TryRead(out var alert)) alerts.Add(alert);
        return alerts;
    }

    [Fact]
    public void Only_error_and_critical_raise_alerts()
    {
        _logger.LogInformation("Info");
        _logger.LogWarning("Warning");
        _logger.LogError("Broke");
        _logger.LogCritical("Broke badly");

        var alerts = Queued();
        Assert.Equal(["Error", "Critical"], alerts.Select(a => a.Level));
        Assert.All(alerts, a =>
        {
            Assert.Equal("WebAPI", a.App);
            Assert.Equal("Production", a.Environment);
            Assert.Equal(Environment.MachineName, a.Instance);
            Assert.Equal("WebAPI.Controllers.AuthController", a.Category);
        });
    }

    [Fact]
    public void The_librarys_own_logs_never_alert()
    {
        var env = new HostingEnvironment { ApplicationName = "WebAPI", EnvironmentName = "Production" };
        var factory = LoggerFactory.Create(b => b.AddProvider(new AlertLoggerProvider(_queue, env, TimeProvider.System)));

        factory.CreateLogger("LoggingService.AlertSender").LogError("Alert could not be sent.");
        factory.CreateLogger($"System.Net.Http.HttpClient.{AlertsExtensions.HttpClientName}.ClientHandler").LogError("x");

        Assert.Empty(Queued());
    }

    [Fact]
    public void An_alert_carries_the_template_and_types_but_no_values()
    {
        const string email = "pat@example.com";
        var inner = new InvalidOperationException($"inner for {email}");
        inner.Data["user"] = email;
        var outer = Thrown(() => throw new ApplicationException($"failed for {email}", inner));
        outer.Data["user"] = email;

        _logger.LogError(new EventId(7), outer, "Failed for {Email}", email);

        var alert = Assert.Single(Queued());
        var json = JsonSerializer.Serialize(alert, JsonSerializerOptions.Web);
        Assert.DoesNotContain(email, json);
        Assert.Equal("Failed for {Email}", alert.Template);
        Assert.Equal(7, alert.EventId);
        Assert.StartsWith("System.ApplicationException\n", alert.Exceptions);
        Assert.Contains("--- inner: System.InvalidOperationException", alert.Exceptions);
        Assert.Contains(nameof(Thrown), alert.Exceptions); // the stack trace is kept
        Assert.Equal("System.ApplicationException", alert.TopExceptionType);
    }

    [Fact]
    public void Aggregate_exceptions_list_every_inner_exception()
    {
        var aggregate = new AggregateException(new TimeoutException(), new ArgumentException());

        _logger.LogError(aggregate, "Batch failed.");

        var alert = Assert.Single(Queued());
        Assert.Contains("--- inner: System.TimeoutException", alert.Exceptions);
        Assert.Contains("--- inner: System.ArgumentException", alert.Exceptions);
    }

    [Fact]
    public void Without_an_exception_or_template_the_fields_are_safe_defaults()
    {
        _logger.Log(LogLevel.Error, default, "raw state, not a template", null, (s, _) => s);

        var alert = Assert.Single(Queued());
        Assert.Equal("(no message template)", alert.Template);
        Assert.Equal("", alert.Exceptions);
        Assert.Equal("", alert.TopExceptionType);
    }

    [Fact]
    public void Oversized_templates_and_stack_traces_are_cut_to_their_limits()
    {
        var deep = Enumerable.Range(0, 2_000).Aggregate<int, Exception>(new Exception(), (e, _) => new Exception("x", e));

        // State built by hand: CA2254 (rightly) refuses a non-constant template in LogError.
        List<KeyValuePair<string, object?>> state = [new("{OriginalFormat}", new string('t', 5_000))];
        _logger.Log(LogLevel.Error, default, state, deep, (_, _) => "");

        var alert = Assert.Single(Queued());
        Assert.Equal(Alert.MaxTemplateLength, alert.Template.Length);
        Assert.True(alert.Exceptions.Length <= Alert.MaxExceptionsLength);
    }

    [Fact]
    public void Logging_never_waits_for_the_sender_and_counts_what_it_drops()
    {
        for (var i = 0; i < 200; i++) _logger.LogError("Broke");

        Assert.Equal(AlertQueue.Capacity, Queued().Count);
        Assert.Equal(200 - AlertQueue.Capacity, _queue.TakeDropped());
        Assert.Equal(0, _queue.TakeDropped());
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("http://email:8080", true)]
    public void Alerts_are_on_only_when_the_email_api_url_is_set(string? baseUrl, bool on)
    {
        var builder = Host.CreateEmptyApplicationBuilder(new());
        if (baseUrl is not null) builder.Configuration.AddInMemoryCollection([new("Alerts:EmailApiBaseUrl", baseUrl)]);

        builder.AddAlerts();

        Assert.Equal(on, builder.Services.Any(d => d.ImplementationType == typeof(AlertLoggerProvider)));
        Assert.Equal(on, builder.Services.Any(d => d.ImplementationType == typeof(AlertSender)));
    }

    [Fact]
    public void An_email_api_url_without_http_fails_at_startup()
    {
        var builder = Host.CreateEmptyApplicationBuilder(new());
        builder.Configuration.AddInMemoryCollection([new("Alerts:EmailApiBaseUrl", "email.test")]);

        var error = Assert.Throws<InvalidOperationException>(() => builder.AddAlerts());
        Assert.Contains("Alerts:EmailApiBaseUrl", error.Message);
    }

    private static Exception Thrown(Action action)
    {
        try { action(); }
        catch (Exception ex) { return ex; }
        throw new InvalidOperationException("did not throw");
    }
}
