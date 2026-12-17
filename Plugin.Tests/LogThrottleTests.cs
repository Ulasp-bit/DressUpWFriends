namespace DressUpWFriends.Plugin.Tests;

// Un error que se repite cada cuadro no debe escribir en el log 60 veces por segundo.
public class LogThrottleTests
{
    [Fact]
    public void Lets_one_message_through_per_interval_and_counts_the_rest()
    {
        var throttle = new LogThrottle(TimeSpan.FromSeconds(60));
        var t0 = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        Assert.True(throttle.ShouldLog(t0, out var skipped));
        Assert.Equal(0, skipped);
        for (var i = 1; i <= 100; i++) Assert.False(throttle.ShouldLog(t0.AddSeconds(i * 0.5), out _));
        Assert.True(throttle.ShouldLog(t0.AddSeconds(61), out skipped));
        Assert.Equal(100, skipped);
    }
}
