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

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<AlertQueue>();
        builder.Services.AddSingleton<ILoggerProvider, AlertLoggerProvider>();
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
