using EveryApp.Core.FileSystem;
using EveryApp.Core.Preflight;
using Ferry.App.Copy;
using Ferry.Engine;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace Ferry.App.Tests;

public class JobRunnerLogTests
{
    private sealed class ListSink : ILogEventSink
    {
        public List<LogEvent> Events { get; } = [];

        public void Emit(LogEvent logEvent) => Events.Add(logEvent);
    }

    [Fact]
    public void Problem_lines_hold_the_kind_and_counts_but_no_part_of_the_path()
    {
        const string secretFolder = "PrivateFolderName";
        const string secretFile = "tax-return-2025.pdf";
        string path = $@"C:\a\{secretFolder}\{secretFile}";
        var result = new CopyResult(
            Copied: 1,
            Skipped: 0,
            Failed: 2,
            Problems:
            [
                new Problem(path, IoErrorKind.AccessDenied, $"Couldn't read {path}"),
                new Problem(path + ".bak", IoErrorKind.SharingViolation, "In use"),
            ],
            PreflightIssues: [new PreflightIssue(default, path, $"Can't use {path}")],
            AllVerified: false)
        {
            MoreProblems = 3,
        };
        var sink = new ListSink();
        using var log = new LoggerConfiguration().WriteTo.Sink(sink).CreateLogger();

        JobRunner.LogResult(log, Guid.NewGuid(), result);

        Assert.NotEmpty(sink.Events);
        string all = string.Join("\n", sink.Events.Select(e => e.RenderMessage(System.Globalization.CultureInfo.InvariantCulture) + " " + string.Join(" ", e.Properties.Values.Select(v => v.ToString()))));
        Assert.DoesNotContain(secretFolder, all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(secretFile, all, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(@"C:\", all, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("AccessDenied", all, StringComparison.Ordinal);
        Assert.Contains("SharingViolation", all, StringComparison.Ordinal);
    }
}
