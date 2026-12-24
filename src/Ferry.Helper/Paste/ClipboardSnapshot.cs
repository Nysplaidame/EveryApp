namespace Ferry.Helper.Paste;

/// <summary>
/// The files (and copy/move intent) on the clipboard as of the last change. Immutable, so the hook thread can read it
/// without a lock. An empty list means "nothing we can take": the paste goes to Windows as normal.
/// </summary>
internal sealed record ClipboardSnapshot(uint Sequence, IReadOnlyList<string> Paths, uint? DropEffect)
{
    public bool HasFiles => Paths.Count > 0;
}
