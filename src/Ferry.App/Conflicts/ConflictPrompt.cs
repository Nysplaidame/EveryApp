using EveryApp.Core.FileSystem;

namespace Ferry.App.Conflicts;

/// <summary>What the person chose in the file-exists prompt.</summary>
public enum ConflictAnswer
{
    Replace,
    Skip,
    KeepBoth,
}

/// <summary>One file-exists question: the file being copied, the one already there, and the name "Keep both" would give the copy.</summary>
public sealed record ConflictPrompt(FileEntry Incoming, FileEntry Existing, string KeepBothName);
