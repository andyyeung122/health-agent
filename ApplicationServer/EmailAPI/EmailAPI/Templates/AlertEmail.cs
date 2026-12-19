using EmailAPI.Controllers;

namespace EmailAPI.Templates;

public static class AlertEmail
{
    // The request is validated first (EmailsController.Alert); topic is the top exception type, or the category.
    public static EmailMessage For(string to, AlertRequest alert, string topic)
    {
        var suppressed = alert.Suppressed switch
        {
            0 => "",
            1 => "1 similar alert was suppressed since the last email.\n",
            var n => $"{n} similar alerts were suppressed since the last email.\n",
        };
        var exceptions = string.IsNullOrEmpty(alert.Exceptions) ? "(no exception)" : alert.Exceptions.TrimEnd();

        return new(to, $"[Health Agent alert] {alert.App} {alert.Level} in {alert.Environment}: {topic}",
            $"""
            {alert.App} ({alert.Environment}, instance {alert.Instance}) logged {(alert.Level == "Error" ? "an" : "a")} {alert.Level} at {alert.OccurredAt.UtcDateTime:yyyy-MM-dd HH:mm:ss} UTC.
            {suppressed}
            Category: {alert.Category} (event {alert.EventId})
            Message template: {alert.Template}
            Trace id: {alert.TraceId ?? "(none)"}

            {exceptions}

            This email has no message text or values, by design. Find the details in the app's logs at that time.
            """);
    }
}
