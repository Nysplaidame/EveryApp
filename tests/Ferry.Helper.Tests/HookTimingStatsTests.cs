using Ferry.Helper.Host;

namespace Ferry.Helper.Tests;

public class HookTimingStatsTests
{
    private const long TicksPerSecond = 10_000_000; // 0.1 us per tick

    [Fact]
    public void Nothing_recorded_gives_no_line()
    {
        Assert.Null(new HookTimingStats().TakeLine(TicksPerSecond));
    }

    [Fact]
    public void Line_has_count_average_and_max_in_microseconds()
    {
        var stats = new HookTimingStats();
        stats.Record(20);  // 2 us
        stats.Record(100); // 10 us
        stats.Record(30);  // 3 us

        Assert.Equal("hook timing: 3 callback(s), average 5.0 us, max 10.0 us", stats.TakeLine(TicksPerSecond));
    }

    [Fact]
    public void Taking_the_line_starts_again_from_zero()
    {
        var stats = new HookTimingStats();
        stats.Record(500);
        Assert.NotNull(stats.TakeLine(TicksPerSecond));
        Assert.Null(stats.TakeLine(TicksPerSecond));

        stats.Record(10);
        Assert.Equal("hook timing: 1 callback(s), average 1.0 us, max 1.0 us", stats.TakeLine(TicksPerSecond));
    }
}
