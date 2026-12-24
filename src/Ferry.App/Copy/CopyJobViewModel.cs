using System.ComponentModel;
using System.Globalization;
using System.IO;
using EveryApp.Core.Jobs;
using EveryApp.Core.Preflight;
using Ferry.Engine;

namespace Ferry.App.Copy;

/// <summary>Where a pasted job is. Starting covers listing, pre-flight checks and waiting for another job on the same drive.</summary>
public enum JobState
{
    Starting,
    Running,
    Paused,
    Verifying,
    Finished,
    FinishedWithProblems,
    Cancelled,
    Failed,
}

/// <summary>
/// What the copy window shows for one pasted job, and its buttons. Every member is used on the window's thread only: the runner hands it
/// progress (<see cref="Apply"/>) and the end (<see cref="Finish"/>, <see cref="Fail"/>, <see cref="MarkCancelled"/>) on that thread.
/// </summary>
public sealed class CopyJobViewModel : INotifyPropertyChanged
{
    private const int MaxProblemItems = 100;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    private readonly CopyMode _mode;
    private readonly string _target;
    private readonly PauseGate _pause;
    private readonly CancellationTokenSource _cancel;
    private readonly IFolderOpener _opener;
    private readonly TimeProvider _time;
    private readonly RelayCommand _pauseCommand;
    private readonly RelayCommand _resumeCommand;
    private readonly RelayCommand _cancelCommand;
    private JobProgress? _last;
    private JobState _beforePause = JobState.Running;
    private string _pausedAt = string.Empty;
    private int _doneCount;

    public CopyJobViewModel(
        CopyMode mode,
        IReadOnlyList<string> sources,
        string target,
        PauseGate pause,
        CancellationTokenSource cancel,
        IFolderOpener opener,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(sources);
        ArgumentOutOfRangeException.ThrowIfZero(sources.Count);
        ArgumentException.ThrowIfNullOrEmpty(target);
        ArgumentNullException.ThrowIfNull(pause);
        ArgumentNullException.ThrowIfNull(cancel);
        ArgumentNullException.ThrowIfNull(opener);

        _mode = mode;
        _target = target;
        _pause = pause;
        _cancel = cancel;
        _opener = opener;
        _time = time ?? TimeProvider.System;
        SourceFolder = CommonParent(sources);
        FromTo = ProgressText.Format(Strings.FromTo, SourceFolder, target);

        _pauseCommand = new RelayCommand(Pause, () => State is JobState.Starting or JobState.Running or JobState.Verifying);
        _resumeCommand = new RelayCommand(Resume, () => State == JobState.Paused);
        _cancelCommand = new RelayCommand(Cancel, () => !IsEnded);
        OpenSourceCommand = new RelayCommand(() => _opener.OpenFolder(SourceFolder));
        OpenDestinationCommand = new RelayCommand(() => _opener.OpenFolder(_target));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public JobState State { get; private set; } = JobState.Starting;

    /// <summary>The one folder the sources sit in (their nearest common parent).</summary>
    public string SourceFolder { get; }

    public string FromTo { get; }

    /// <summary>The Cancel button's tooltip: says "move" during a move.</summary>
    public string CancelTip => _mode == CopyMode.Move ? Strings.TipCancelMove : Strings.TipCancel;

    public string Title => State switch
    {
        JobState.Paused => _last is { FilesTotal: > 0 } p
            ? p.FilesTotal == 1 ? Strings.TitlePausedOne : ProgressText.Format(Strings.TitlePausedMany, ProgressText.Count(p.FilesTotal))
            : WorkingTitle(0),
        JobState.Verifying => Strings.TitleVerifying,
        JobState.Finished => DoneTitle(_doneCount),
        JobState.FinishedWithProblems => Strings.TitleFinishedWithProblems,
        JobState.Cancelled => Strings.TitleCancelled,
        JobState.Failed => _mode == CopyMode.Move ? Strings.TitleFailedMove : Strings.TitleFailedCopy,
        _ => WorkingTitle(_last?.FilesTotal ?? 0),
    };

    /// <summary>0 to 100, for the bar.</summary>
    public double Percent { get; private set; }

    public string PercentText => ProgressText.Format(Strings.Percent, (int)Percent);

    public string TimeLeftText
    {
        get
        {
            if (State == JobState.Paused)
            {
                return ProgressText.Format(Strings.PausedAt, _pausedAt);
            }

            if (IsEnded || _last is null)
            {
                return string.Empty;
            }

            if (_last.Phase == "Waiting")
            {
                return Strings.WaitingForDrive;
            }

            if (_last.Remaining is not { } left)
            {
                return string.Empty;
            }

            if (left < TimeSpan.FromMinutes(1))
            {
                return Strings.TimeLeftUnderMinute;
            }

            var minutes = (long)Math.Round(left.TotalMinutes, MidpointRounding.AwayFromZero);
            return minutes < 60
                ? ProgressText.Format(Strings.TimeLeftMinutes, minutes)
                : ProgressText.Format(Strings.TimeLeftHours, minutes / 60, minutes % 60);
        }
    }

    public string SummaryLine
    {
        get
        {
            if (_last is not { } p || IsEnded || p.FilesTotal == 0)
            {
                return string.Empty;
            }

            var sizes = ProgressText.Format(Strings.SizeOf, ProgressText.Size(p.BytesDone), ProgressText.Size(p.BytesTotal));
            var file = ProgressText.Format(Strings.FileOf, ProgressText.Count(Math.Min(p.FilesDone + 1, p.FilesTotal)), ProgressText.Count(p.FilesTotal));
            var middle = State == JobState.Paused ? null : ProgressText.Speed(p.BytesPerSecond);
            string[] parts = middle is null ? [sizes, file, Strings.NothingLostWhilePaused] : [sizes, middle, file];
            return string.Join(Strings.SummarySeparator, parts);
        }
    }

    public string CurrentFileName => IsEnded || _last?.CurrentFile is not { } file ? string.Empty : Path.GetFileName(file);

    /// <summary>
    /// "1.21 GB of 3.84 GB" for the current file. The engine's job progress does not carry the current file's own bytes yet, so this stays empty
    /// and the window hides the per-file bar until it does.
    /// </summary>
    public string CurrentFileText { get; } = string.Empty;

    /// <summary>The closing sentence once the job has ended (empty while it runs). Problems add where the log is.</summary>
    public string FinishedText { get; private set; } = string.Empty;

    /// <summary>
    /// The items that failed, as "name: reason" (at most <see cref="MaxProblemItems"/>, then "and N more"). The log keeps no file names, so
    /// this is where a person finds out which files to look at. Empty unless the job finished with problems.
    /// </summary>
    public IReadOnlyList<string> ProblemItems { get; private set; } = [];

    public bool HasProblemItems => ProblemItems.Count > 0;

    /// <summary>True only for a clean finish: the window closes itself 4 seconds later.</summary>
    public bool AutoClose => State == JobState.Finished;

    /// <summary>Every item done with nothing skipped, failed or cancelled: what the helper is told.</summary>
    public bool IsComplete => State == JobState.Finished;

    public bool IsEnded => State is JobState.Finished or JobState.FinishedWithProblems or JobState.Cancelled or JobState.Failed;

    /// <summary>For the window: the working layout (bars, Pause or Resume, Cancel) while true, the closing layout once the job has ended.</summary>
    public bool IsActive => !IsEnded;

    public bool ShowPause => IsActive && State != JobState.Paused;

    public bool ShowResume => State == JobState.Paused;

    public System.Windows.Input.ICommand PauseCommand => _pauseCommand;

    public System.Windows.Input.ICommand ResumeCommand => _resumeCommand;

    public System.Windows.Input.ICommand CancelCommand => _cancelCommand;

    public System.Windows.Input.ICommand OpenSourceCommand { get; }

    public System.Windows.Input.ICommand OpenDestinationCommand { get; }

    public void Apply(JobProgress progress)
    {
        ArgumentNullException.ThrowIfNull(progress);
        if (IsEnded)
        {
            return;
        }

        _last = progress;
        var phaseState = progress.Phase switch
        {
            "Copying" => JobState.Running,
            "Verifying" => JobState.Verifying,
            _ => JobState.Starting,
        };
        if (State == JobState.Paused)
        {
            _beforePause = phaseState;
        }
        else
        {
            State = phaseState;
        }

        Percent = PercentOf(progress);
        Changed();
    }

    public void Finish(CopyResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        if (IsEnded)
        {
            return;
        }

        var blocking = result.PreflightIssues.FirstOrDefault(IsBlocking);
        if (blocking is not null || (result.Stopped && result.Copied == 0 && result.Failed == 0))
        {
            var reason = blocking?.Message ?? (result.Problems.Count > 0 ? result.Problems[0].Message : null) ?? string.Empty;
            End(JobState.Failed, ProgressText.Format(Strings.FailedNothingCopied, Sentence(reason)).TrimEnd());
            return;
        }

        _doneCount = result.Copied;
        var hasProblems = result.Skipped > 0 || result.Failed > 0 || result.Problems.Count > 0 || result.PreflightIssues.Count > 0
            || result.MoreProblems > 0 || result.Stopped;
        if (!hasProblems)
        {
            Percent = 100;
            End(JobState.Finished, DoneTitle(result.Copied));
            return;
        }

        var parts = new List<string>(2);
        if (result.Skipped > 0)
        {
            parts.Add(result.Skipped == 1 ? Strings.SkippedOne : ProgressText.Format(Strings.SkippedMany, ProgressText.Count(result.Skipped)));
        }

        if (result.Failed > 0)
        {
            parts.Add(ProgressText.Format(_mode == CopyMode.Move ? Strings.NotMoved : Strings.NotCopied, ProgressText.Count(result.Failed)));
        }

        var what = parts.Count switch
        {
            0 => Strings.SmallProblems,
            1 => parts[0],
            _ => ProgressText.Format(Strings.ProblemsAnd, parts[0], parts[1]),
        };
        ProblemItems = ListProblems(result);
        var sentence = ProgressText.Format(HasProblemItems ? Strings.ProblemsSentenceListed : Strings.ProblemsSentence, DoneTitle(result.Copied), what);
        End(JobState.FinishedWithProblems, sentence);
    }

    private static List<string> ListProblems(CopyResult result)
    {
        var items = new List<string>(Math.Min(result.Problems.Count, MaxProblemItems) + 1);
        foreach (var problem in result.Problems.Take(MaxProblemItems))
        {
            items.Add(ProgressText.Format(Strings.ProblemItem, problem.Path, problem.Message));
        }

        int more = Math.Max(0, result.Problems.Count - MaxProblemItems) + result.MoreProblems;
        if (items.Count > 0 && more > 0)
        {
            items.Add(ProgressText.Format(Strings.ProblemsMore, ProgressText.Count(more)));
        }

        return items;
    }

    /// <summary>The engine stopped with an unexpected error, or the job could not start.</summary>
    public void Fail(string message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (!IsEnded)
        {
            End(JobState.Failed, message);
        }
    }

    /// <summary>The engine stopped because the job was cancelled (normally already shown by <see cref="CancelCommand"/>).</summary>
    public void MarkCancelled()
    {
        if (!IsEnded)
        {
            End(JobState.Cancelled, CancelledText());
        }
    }

    private void Pause()
    {
        _pause.Pause();
        _beforePause = State;
        _pausedAt = _time.GetLocalNow().ToString("HH:mm", Invariant);
        State = JobState.Paused;
        Changed();
    }

    private void Resume()
    {
        _pause.Resume();
        State = _beforePause;
        Changed();
    }

    private void Cancel()
    {
        // The engine stops at its next safe point and leaves the job resumable; the window shows it as stopped straight away.
        _cancel.Cancel();
        End(JobState.Cancelled, CancelledText());
    }

    private void End(JobState state, string text)
    {
        State = state;
        FinishedText = text;
        Changed();
    }

    private void Changed()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); // every property: cheap at 10 updates a second
        _pauseCommand.Refresh();
        _resumeCommand.Refresh();
        _cancelCommand.Refresh();
    }

    private string CancelledText() => _mode == CopyMode.Move ? Strings.CancelledMove : Strings.CancelledCopy;

    private string WorkingTitle(int files) => (_mode, files) switch
    {
        (CopyMode.Move, 0) => Strings.TitleMovingUncounted,
        (CopyMode.Move, 1) => Strings.TitleMovingOne,
        (CopyMode.Move, _) => ProgressText.Format(Strings.TitleMovingMany, ProgressText.Count(files)),
        (_, 0) => Strings.TitleCopyingUncounted,
        (_, 1) => Strings.TitleCopyingOne,
        _ => ProgressText.Format(Strings.TitleCopyingMany, ProgressText.Count(files)),
    };

    private string DoneTitle(int files) => (_mode, files) switch
    {
        (CopyMode.Move, 1) => Strings.FinishedMovedOne,
        (CopyMode.Move, _) => ProgressText.Format(Strings.FinishedMovedMany, ProgressText.Count(files)),
        (_, 1) => Strings.FinishedCopiedOne,
        _ => ProgressText.Format(Strings.FinishedCopiedMany, ProgressText.Count(files)),
    };

    /// <summary>Rounded, but never 100 before the last byte is done.</summary>
    private static double PercentOf(JobProgress p)
    {
        double done = p.BytesTotal > 0 ? (double)p.BytesDone / p.BytesTotal : p.FilesTotal > 0 ? (double)p.FilesDone / p.FilesTotal : 0;
        var percent = Math.Round(Math.Clamp(done, 0, 1) * 100, MidpointRounding.AwayFromZero);
        var finished = p.BytesTotal > 0 ? p.BytesDone >= p.BytesTotal : p.FilesTotal > 0 && p.FilesDone >= p.FilesTotal;
        return finished ? 100 : Math.Min(percent, 99);
    }

    /// <summary>Same rule as the command line: these warnings let the copy go ahead; anything else stops it before a byte is written.</summary>
    private static bool IsBlocking(PreflightIssue issue) =>
        issue.Code is not (PreflightCode.PathTooLong or PreflightCode.TrailingDotOrSpace or PreflightCode.FreeSpaceUnknown or PreflightCode.ZoneMarkerNotKept);

    private static string Sentence(string text) =>
        text.Length == 0 || text.EndsWith('.') ? text : text + ".";

    private static string CommonParent(IReadOnlyList<string> sources)
    {
        static string ParentOf(string path) => Path.GetDirectoryName(path) ?? path; // a drive or share root stands for itself

        var common = ParentOf(sources[0]);
        foreach (var source in sources.Skip(1))
        {
            var parent = ParentOf(source);
            while (!IsSameOrInside(parent, common))
            {
                var up = Path.GetDirectoryName(common);
                if (up is null)
                {
                    return ParentOf(sources[0]); // different drives: show where the first one came from
                }

                common = up;
            }
        }

        return common;
    }

    private static bool IsSameOrInside(string path, string folder) =>
        string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(folder.EndsWith('\\') ? folder : folder + "\\", StringComparison.OrdinalIgnoreCase);
}
