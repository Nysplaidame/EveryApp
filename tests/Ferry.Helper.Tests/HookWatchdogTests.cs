using Ferry.Helper.Host;

namespace Ferry.Helper.Tests;

public class HookWatchdogTests
{
    [Fact]
    public void Watchdog_reinstalls_when_input_is_newer_than_the_last_callback()
    {
        Assert.True(HookWatchdog.NeedsReinstall(lastInputTick: 5000, lastCallbackTick: 3000));
        Assert.False(HookWatchdog.NeedsReinstall(lastInputTick: 5000, lastCallbackTick: 4500));

        // Exactly one second is still fine; one tick more is not.
        Assert.False(HookWatchdog.NeedsReinstall(5000, 4000));
        Assert.True(HookWatchdog.NeedsReinstall(5001, 4000));

        // A callback newer than the last input (a key that only the hook saw) is fine.
        Assert.False(HookWatchdog.NeedsReinstall(5000, 6000));

        // The 49.7-day tick wrap-around: input just after the wrap, callback just before it.
        Assert.False(HookWatchdog.NeedsReinstall(lastInputTick: 200, lastCallbackTick: uint.MaxValue - 100));
        Assert.True(HookWatchdog.NeedsReinstall(lastInputTick: 2000, lastCallbackTick: uint.MaxValue - 100));
    }
}
