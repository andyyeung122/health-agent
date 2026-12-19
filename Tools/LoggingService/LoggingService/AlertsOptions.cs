namespace LoggingService;

// The app's "Alerts" config section. Recipients are not here: they live in EmailAPI (Alerts:To).
public sealed class AlertsOptions
{
    // Unset or empty: alerts are off.
    public string? EmailApiBaseUrl { get; set; }
    public int CooldownMinutes { get; set; } = 15;
    public int MaxPerHour { get; set; } = 10;
}
