using System.Globalization;

namespace Ferry.Helper.Host;

/// <summary>
/// How long the keyboard hook callback takes, over a stretch of time: count, total and slowest, in Stopwatch ticks.
/// Plain fields, no locks, no allocation in <see cref="Record"/>, so it is safe to call from inside the hook callback.
/// <para>Windows runs a low-level hook's callback on the thread that installed it, inside that thread's message loop.
/// <see cref="Record"/> and <see cref="TakeLine"/> are both called from that one thread (the callback and the
/// watchdog timer), so they never overlap. If that ever changes, a reader could see slightly torn values: that is
/// acceptable for a log line, but nothing here may be used for decisions.</para>
/// </summary>
internal sealed class HookTimingStats
{
    private long _count;
    private long _sumTicks;
    private long _maxTicks;

    /// <summary>Adds one callback. Allocation-free.</summary>
    public void Record(long elapsedTicks)
    {
        _count++;
        _sumTicks += elapsedTicks;
        if (elapsedTicks > _maxTicks) _maxTicks = elapsedTicks;
    }

    /// <summary>The log line for what was recorded since the last call, then starts again from zero. Null if nothing was recorded.</summary>
    public string? TakeLine(long ticksPerSecond)
    {
        if (_count == 0) return null;
        string line = Format(_count, _sumTicks, _maxTicks, ticksPerSecond);
        _count = 0;
        _sumTicks = 0;
        _maxTicks = 0;
        return line;
    }

    /// <summary>"hook timing: 120 callback(s), average 3.2 us, max 41.0 us".</summary>
    internal static string Format(long count, long sumTicks, long maxTicks, long ticksPerSecond)
    {
        double toUs = 1_000_000.0 / ticksPerSecond;
        double average = count == 0 ? 0 : sumTicks * toUs / count;
        return string.Create(CultureInfo.InvariantCulture,
            $"hook timing: {count} callback(s), average {average:F1} us, max {maxTicks * toUs:F1} us");
    }
}
