using Ferry.App.Intake;
using Ferry.Handoff;

namespace Ferry.App.Tests;

public class JobIntakeTests
{
    private static HandoffJob Job(string target, params string[] sources) =>
        new(HandoffCodec.CurrentVersion, Guid.NewGuid(), HandoffMode.Copy, sources, target);

    [Theory]
    [InlineData(@"C:\a\f.txt", @"C:\a", "same folder")]
    [InlineData(@"C:\a\f.txt", @"c:\A\", "same folder")]
    [InlineData(@"C:\a", @"C:\a\b", "inside a source")]
    [InlineData(@"C:\a", @"C:\a", "inside a source")]
    [InlineData(@"\\server\share\a\f.txt", @"\\server\share\a", "same folder")]
    public void Refuses(string source, string target, string reasonContains)
    {
        var result = JobIntake.Check(Job(target, source));

        var refused = Assert.IsType<IntakeResult.Refused>(result);
        Assert.Contains(reasonContains, refused.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(@"C:\a\f.txt", @"C:\b")]
    [InlineData(@"C:\a\f.txt", @"\\server\share\in")]
    [InlineData(@"C:\ab\f.txt", @"C:\a")]
    public void Accepts(string source, string target)
    {
        var job = Job(target, source);

        var accepted = Assert.IsType<IntakeResult.Accepted>(JobIntake.Check(job));
        Assert.Equal(job.JobId, accepted.Job.JobId);
        Assert.Equal(job.Mode, accepted.Job.Mode);
        Assert.Equal(job.Sources, accepted.Job.Sources);
        Assert.Equal(job.Target, accepted.Job.Target);
    }

    [Fact]
    public void Accepted_job_carries_the_normalised_paths_that_were_checked()
    {
        var job = Job(@"C:\b\new\..\", @"C:\a\.\f.txt", @"C:\a\sub\..\g.txt");

        var accepted = Assert.IsType<IntakeResult.Accepted>(JobIntake.Check(job));

        Assert.Equal([@"C:\a\f.txt", @"C:\a\g.txt"], accepted.Job.Sources);
        Assert.Equal(@"C:\b", accepted.Job.Target);
    }

    [Fact]
    public void Same_folder_needs_every_source_in_the_target()
    {
        var result = JobIntake.Check(Job(@"C:\a", @"C:\a\f.txt", @"C:\z\g.txt"));

        Assert.IsType<IntakeResult.Accepted>(result);
    }

    [Fact]
    public void Folder_into_its_own_subfolder_is_refused_among_several_sources()
    {
        var result = JobIntake.Check(Job(@"C:\a\x\y", @"C:\q\f.txt", @"C:\a\x"));

        var refused = Assert.IsType<IntakeResult.Refused>(result);
        Assert.Contains("inside a source", refused.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Relative_or_device_paths_are_refused()
    {
        string[] bad =
        [
            @"a\b",
            @"\\?\GLOBALROOT\x",
            @"\\.\pipe\x",
            @"\\localhost\pipe\x",
            @"\\server\PIPE\x",
            @"\\127.0.0.1\Pipe",
            @"\\server\mailslot\x",
            @"\\server\MailSlot",
            @"\??\C:\x",
            @"\\?\C:\x",
            @"//./pipe/x",
            @"C:x",
            @"\rooted",
            @"C:/a/b",
            @"\\server",
            @"\\server\",
            "C:\\a\\b|c",
            "C:\\a\\b\0c",
            @"C:\a\b?",
        ];

        foreach (string path in bad)
        {
            Assert.IsType<IntakeResult.Refused>(JobIntake.Check(Job(@"C:\target", path)));
            Assert.IsType<IntakeResult.Refused>(JobIntake.Check(Job(path, @"C:\a\f.txt")));
        }
    }
}
