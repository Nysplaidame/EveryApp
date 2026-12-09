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
    [InlineData(@"X:\a\report..txt", @"X:\b")] // dots inside a name are fine; only a dot segment or a trailing dot is refused
    [InlineData(@"X:\a\a.b", @"X:\b")]
    [InlineData(@"X:\a\.hidden", @"X:\b")]
    [InlineData(@"X:\a\f.txt", @"X:\b\v1.2.3")]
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
        var job = Job(@"C:\b\", @"C:\a\f.txt", @"\\server\share\g\");

        var accepted = Assert.IsType<IntakeResult.Accepted>(JobIntake.Check(job));

        Assert.Equal([@"C:\a\f.txt", @"\\server\share\g"], accepted.Job.Sources);
        Assert.Equal(@"C:\b", accepted.Job.Target);
    }

    [Theory]
    [InlineData(@"C:\b\new\..\")]
    [InlineData(@"C:\a\.\f.txt")]
    [InlineData(@"C:\a\sub\..\g.txt")]
    [InlineData(@"C:\a\..")]
    [InlineData(@"C:\..\a")]
    [InlineData(@"\\s\x\..\pipe\y")]
    [InlineData(@"\\s\pipe.\y")]
    [InlineData(@"\\s\pipe \y")]
    [InlineData(@"\\s\mailslot.\y")]
    [InlineData(@"\\S\PIPE\x")]
    [InlineData(@"\\127.0.0.1\pipe\x")]
    [InlineData(@"\\server\share\x\.\y")]
    [InlineData(@"\\server\share\x\..\y")]
    [InlineData(@"C:\a\name.\f")]
    [InlineData(@"C:\a\name \f")]
    [InlineData(@"C:\a\f.txt.")]
    public void Dot_segments_trailing_dots_and_pipe_shares_are_refused_in_either_position(string bad)
    {
        Assert.IsType<IntakeResult.Refused>(JobIntake.Check(Job(@"C:\target", bad)));
        Assert.IsType<IntakeResult.Refused>(JobIntake.Check(Job(bad, @"C:\a\f.txt")));
    }

    [Fact]
    public void Same_folder_is_refused_when_any_source_is_already_in_the_target()
    {
        // A selection from search results or a library can mix folders. The engine would block the whole job,
        // so the helper must fall back to Windows' paste instead.
        var result = JobIntake.Check(Job(@"C:\a", @"C:\a\f.txt", @"C:\z\g.txt"));

        var refused = Assert.IsType<IntakeResult.Refused>(result);
        Assert.Contains("same folder", refused.Reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Sources_all_outside_the_target_are_accepted()
    {
        var result = JobIntake.Check(Job(@"C:\a", @"C:\y\f.txt", @"C:\z\g.txt"));

        Assert.IsType<IntakeResult.Accepted>(result);
    }

    [Fact]
    public void Desktop_style_target_is_checked_like_any_other_folder()
    {
        var result = JobIntake.Check(Job(@"C:\Users\x\Desktop", @"C:\Users\x\Desktop\f.txt", @"C:\z\g.txt"));

        Assert.IsType<IntakeResult.Refused>(result);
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
