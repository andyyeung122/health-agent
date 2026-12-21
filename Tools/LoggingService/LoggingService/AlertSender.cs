using System.Net.Http.Json;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace LoggingService;

// Reads the queue, applies the throttle and posts to EmailAPI. Nothing may escape ExecuteAsync:
// the host would log it as an error, or stop the app.
public sealed class AlertSender(AlertQueue queue, AlertThrottle throttle, IHttpClientFactory http, ILogger<AlertSender> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var alert in queue.Reader.ReadAllAsync(stoppingToken))
            {
                if (throttle.Admit(alert, queue.TakeDropped()) is { } admitted)
                    await Send(admitted, stoppingToken);
            }
        }
        catch (Exception) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down, maybe with services already disposed: queued alerts are dropped (draining is deferred in the spec).
        }
    }

    private async Task Send(Alert alert, CancellationToken stoppingToken)
    {
        try
        {
            var client = http.CreateClient(AlertsExtensions.HttpClientName);
            using var response = await client.PostAsJsonAsync("emails/alert", alert, stoppingToken);
            response.EnsureSuccessStatusCode();
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            // Warning, from this library's category: below the alert level, and skipped by AlertLogger anyway.
            logger.LogWarning(ex, "Alert email could not be sent through EmailAPI; it is dropped.");
        }
    }
}
