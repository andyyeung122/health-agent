namespace LoggingService;

// One alert per key per cooldown, at most maxPerHour in all. Used only by AlertSender's single loop, so not thread-safe.
public sealed class AlertThrottle(TimeProvider time, TimeSpan cooldown, int maxPerHour)
{
    // One entry per distinct key; keys come from constant templates and types in code, so this stays small.
    private readonly Dictionary<string, (DateTimeOffset LastSent, int Suppressed)> _keys = [];
    private readonly Queue<DateTimeOffset> _sentInLastHour = new();
    private int _unreported; // cut by the hourly cap or dropped by the queue: reported on the next alert of any key

    // The alert to send, with its suppressed count, or null to suppress it.
    public Alert? Admit(Alert alert, int queueDrops = 0)
    {
        var now = time.GetUtcNow();
        _unreported += queueDrops;
        var key = $"{alert.App}|{alert.Category}|{alert.Template}|{alert.TopExceptionType}";

        var seen = _keys.TryGetValue(key, out var state);
        if (seen && now - state.LastSent < cooldown)
        {
            _keys[key] = state with { Suppressed = state.Suppressed + 1 };
            return null;
        }

        while (_sentInLastHour.Count > 0 && now - _sentInLastHour.Peek() >= TimeSpan.FromHours(1)) _sentInLastHour.Dequeue();
        if (_sentInLastHour.Count >= maxPerHour)
        {
            _unreported++;
            return null;
        }

        _sentInLastHour.Enqueue(now);
        _keys[key] = (now, 0);
        var suppressed = state.Suppressed + _unreported;
        _unreported = 0;
        return alert with { Suppressed = suppressed };
    }
}
