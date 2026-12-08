using Ferry.App.Copy;
using Ferry.Engine;

namespace Ferry.App.Tests;

public class LatestProgressTests
{
    private static JobProgress At(long bytes) => new(bytes, 100, 0, 1, 0, null, null, "Copying");

    [Fact]
    public void Keeps_only_the_newest_report_until_it_is_taken()
    {
        var latest = new LatestProgress();
        Assert.Null(latest.Take());

        latest.Report(At(1));
        latest.Report(At(2));

        Assert.Equal(2, latest.Take()!.BytesDone);
        Assert.Null(latest.Take());
    }
}
