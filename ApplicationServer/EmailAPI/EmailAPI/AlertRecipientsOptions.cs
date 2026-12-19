namespace EmailAPI;

// Alerts:To: who gets alert emails. Only config decides; POST /emails/alert has no recipient field.
public sealed class AlertRecipientsOptions
{
    public string[] To { get; set; } = [];
}
