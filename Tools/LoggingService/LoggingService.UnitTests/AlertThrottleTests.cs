namespace LoggingService.UnitTests;

public class AlertThrottleTests
{
    private readonly Clock _clock = new();
    private readonly AlertThrottle _throttle;

    public AlertThrottleTests() => _throttle = new AlertThrottle(_clock, TimeSpan.FromMinutes(15), maxPerHour: 10);

    private static Alert Of(string template, string exceptions = "System.TimeoutException\n") =>
        new("WebAPI", "Production", "host", "Error", "Cat", 0, template, exceptions, null, DateTimeOffset.UnixEpoch);

    [Fact]
    public void The_same_key_is_sent_once_per_cooldown_and_then_reports_what_it_suppressed()
    {
        Assert.Equal(0, _throttle.Admit(Of("Broke"))?.Suppressed);
        _clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Null(_throttle.Admit(Of("Broke")));
        Assert.Null(_throttle.Admit(Of("Broke")));

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.Equal(2, _throttle.Admit(Of("Broke"))?.Suppressed);
    }

    [Fact]
    public void Different_templates_or_exception_types_are_different_keys()
    {
        Assert.NotNull(_throttle.Admit(Of("Broke")));
        Assert.NotNull(_throttle.Admit(Of("Other")));
        Assert.NotNull(_throttle.Admit(Of("Broke", "System.ArgumentException\n")));
    }

    [Fact]
    public void At_most_max_per_hour_are_sent_and_the_rest_are_reported_on_the_next_send()
    {
        for (var i = 0; i < 10; i++) Assert.NotNull(_throttle.Admit(Of($"T{i}")));
        Assert.Null(_throttle.Admit(Of("T10")));

        _clock.Advance(TimeSpan.FromHours(1));
        Assert.Equal(1, _throttle.Admit(Of("T11"))?.Suppressed);
    }

    [Fact]
    public void Queue_drops_are_reported_on_the_next_send()
    {
        Assert.Equal(5, _throttle.Admit(Of("Broke"), queueDrops: 5)?.Suppressed);
        Assert.Equal(0, _throttle.Admit(Of("Other"))?.Suppressed);
    }

    private sealed class Clock : TimeProvider
    {
        private DateTimeOffset _now = new(2026, 12, 19, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }
}
