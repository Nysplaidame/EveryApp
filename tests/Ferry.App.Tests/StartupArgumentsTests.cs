namespace Ferry.App.Tests;

public class StartupArgumentsTests
{
    [Fact]
    public void Parses_both_handles_in_either_order()
    {
        var a = StartupArguments.Parse(["--handoff-in", "12", "--handoff-out", "34"]);
        var b = StartupArguments.Parse(["--handoff-out", "34", "--handoff-in", "12"]);

        Assert.Equal(new StartupArguments("12", "34"), a);
        Assert.Equal(a, b);
    }

    [Theory]
    [InlineData]
    [InlineData("--handoff-in", "12")]
    [InlineData("--handoff-in", "12", "--handoff-out")]
    [InlineData("--handoff-in", "12", "--handoff-in", "13")]
    [InlineData("--handoff-in", "12", "--handoff-out", "x")]
    [InlineData("--handoff-in", "-1", "--handoff-out", "3")]
    [InlineData("--handoff-in", "12", "--handoff-out", "34", "extra")]
    [InlineData("--other", "12", "--handoff-out", "34")]
    public void Anything_else_is_null(params string[] args)
    {
        Assert.Null(StartupArguments.Parse(args));
    }
}
