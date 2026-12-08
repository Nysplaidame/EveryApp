using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows.Input;
using EveryApp.Core.FileSystem;
using Ferry.App.Copy;

namespace Ferry.App.Conflicts;

/// <summary>
/// What the file-exists prompt shows for <see cref="ConflictPromptQueue.Current"/>, and its three answers. Used on the window's thread: the
/// queue raises its changes there. Each answer names the question it was shown for, so a late click never answers the next one.
/// </summary>
public sealed class ConflictPromptViewModel : INotifyPropertyChanged
{
    /// <summary>Write times closer than this count as the same, as in <see cref="ConflictComparison"/>.</summary>
    private static readonly TimeSpan SameAgeWithin = TimeSpan.FromSeconds(2);

    private readonly ConflictPromptQueue _queue;
    private bool _applyToAll;

    public ConflictPromptViewModel(ConflictPromptQueue queue)
    {
        ArgumentNullException.ThrowIfNull(queue);
        _queue = queue;
        _queue.PropertyChanged += (_, _) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        ReplaceCommand = new RelayCommand(() => Answer(ConflictAnswer.Replace));
        SkipCommand = new RelayCommand(() => Answer(ConflictAnswer.Skip));
        KeepBothCommand = new RelayCommand(() => Answer(ConflictAnswer.KeepBoth));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public ConflictPrompt? Prompt => _queue.Current;

    public bool HasPrompt => Prompt is not null;

    public string FileName => Prompt is { } p ? Path.GetFileName(p.Incoming.FullPath) : string.Empty;

    public string QuestionRest => Prompt is { } p ? ProgressText.Format(Strings.ConflictQuestion, FolderOf(p.Existing)) : string.Empty;

    public string IncomingFolder => Prompt is { } p ? ProgressText.Format(Strings.ConflictFrom, FolderOf(p.Incoming)) : string.Empty;

    public string ExistingFolder => Prompt is { } p ? ProgressText.Format(Strings.ConflictIn, FolderOf(p.Existing)) : string.Empty;

    public string IncomingName => FileName;

    public string ExistingName => Prompt is { } p ? Path.GetFileName(p.Existing.FullPath) : string.Empty;

    public string IncomingSize => Prompt is { } p ? ProgressText.Size(p.Incoming.Length) : string.Empty;

    public string ExistingSize => Prompt is { } p ? ProgressText.Size(p.Existing.Length) : string.Empty;

    public string IncomingDate => Prompt is { } p ? DateText(p.Incoming) : string.Empty;

    public string ExistingDate => Prompt is { } p ? DateText(p.Existing) : string.Empty;

    public bool IncomingIsNewer => Prompt is { } p && p.Incoming.LastWriteTimeUtc - p.Existing.LastWriteTimeUtc > SameAgeWithin;

    public bool ExistingIsNewer => Prompt is { } p && p.Existing.LastWriteTimeUtc - p.Incoming.LastWriteTimeUtc > SameAgeWithin;

    public string Comparison => Prompt is { } p
        ? ConflictComparison.Describe(p.Incoming, p.Existing) + " " + Strings.ConflictOthersKeepCopying
        : string.Empty;

    public bool HasMore => _queue.WaitingCount > 0;

    /// <summary>"(11 more)"; empty (and hidden) at 0.</summary>
    public string MoreText => _queue.WaitingCount is var n and > 0 ? ProgressText.Format(Strings.ConflictMore, ProgressText.Count(n)) : string.Empty;

    public string KeepBothHint => Prompt is { } p ? ProgressText.Format(Strings.ConflictKeepBothHint, p.KeepBothName) : string.Empty;

    public bool ApplyToAll
    {
        get => _applyToAll;
        set
        {
            if (_applyToAll != value)
            {
                _applyToAll = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ApplyToAll)));
            }
        }
    }

    public ICommand ReplaceCommand { get; }

    public ICommand SkipCommand { get; }

    public ICommand KeepBothCommand { get; }

    private void Answer(ConflictAnswer answer)
    {
        if (Prompt is not { } shown)
        {
            return;
        }

        var all = ApplyToAll;
        ApplyToAll = false; // every new question starts unticked
        _queue.Answer(shown, answer, all);
    }

    private static string FolderOf(FileEntry entry) => Path.GetDirectoryName(entry.FullPath) ?? entry.FullPath;

    private static string DateText(FileEntry entry) =>
        entry.LastWriteTimeUtc.ToLocalTime().ToString("d MMM yyyy, HH:mm", CultureInfo.InvariantCulture);
}
