using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LoggingService;

public static class AlertsExtensions
{
    // Named HttpClient for POST /emails/alert; tests swap its primary handler.
    public const string HttpClientName = "LoggingService.Alerts";

    // Emails Error/Critical logs through EmailAPI (spec/SPEC-logging.md). Off unless Alerts:EmailApiBaseUrl is set.
    public static IHostApplicationBuilder AddAlerts(this IHostApplicationBuilder builder)
    {
        var options = builder.Configuration.GetSection("Alerts").Get<AlertsOptions>() ?? new();
        if (string.IsNullOrWhiteSpace(options.EmailApiBaseUrl))
        {
            builder.Services.AddHostedService<AlertsOffNotice>();
            return builder;
        }

        // Fail at startup, not on the first alert, if the URL is unusable.
        if (!Uri.TryCreate(options.EmailApiBaseUrl, UriKind.Absolute, out var baseUrl)
            || baseUrl.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("Alerts:EmailApiBaseUrl must be an absolute http(s) URL.");

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<AlertQueue>();
        builder.Services.AddSingleton<ILoggerProvider, AlertLoggerProvider>();
        builder.Services.AddSingleton(sp => new AlertThrottle(
            sp.GetRequiredService<TimeProvider>(), TimeSpan.FromMinutes(options.CooldownMinutes), options.MaxPerHour));
        builder.Services.AddHttpClient(HttpClientName, c =>
        {
            c.BaseAddress = baseUrl;
            c.Timeout = TimeSpan.FromSeconds(5);
        });
        builder.Services.AddHostedService<AlertSender>();
        return builder;
    }

    private sealed class AlertsOffNotice(ILogger<AlertsOffNotice> logger) : IHostedService
    {
        public Task StartAsync(CancellationToken cancellationToken)
        {
            logger.LogInformation("Alert emails are off: Alerts:EmailApiBaseUrl is not set.");
            return Task.CompletedTask;
        }

        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
