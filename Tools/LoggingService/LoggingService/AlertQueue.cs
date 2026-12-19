using System.Threading.Channels;

namespace LoggingService;

// Between the logger (any thread, must never wait) and AlertSender (one reader).
public sealed class AlertQueue
{
    public const int Capacity = 100;

    // Wait mode, but only ever written with TryWrite: it returns false when full, so a drop can be
    // counted. (The Drop* modes report success for the item they drop.)
    private readonly Channel<Alert> _channel = Channel.CreateBounded<Alert>(
        new BoundedChannelOptions(Capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = true });

    private int _dropped;

    public ChannelReader<Alert> Reader => _channel.Reader;

    public void Write(Alert alert)
    {
        if (!_channel.Writer.TryWrite(alert)) Interlocked.Increment(ref _dropped);
    }

    // Drops since the last call; the sender reports them as suppressed on the next alert.
    public int TakeDropped() => Interlocked.Exchange(ref _dropped, 0);
}
