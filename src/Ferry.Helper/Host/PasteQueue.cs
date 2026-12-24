using Ferry.Helper.Paste;

namespace Ferry.Helper.Host;

/// <summary>One swallowed paste, as the hook saw it. Filled in the hook: no allocation.</summary>
internal struct PasteRequest
{
    public nint Foreground;
    public nint ActiveTab;
    public ForegroundKind Kind;

    /// <summary>The trusted Explorer process that owns <see cref="Foreground"/>, as the hook checked it.</summary>
    public uint ExplorerPid;
    public ClipboardSnapshot? Snapshot;

    /// <summary><see cref="System.Diagnostics.Stopwatch"/> timestamp when the hook queued it.</summary>
    public long QueuedAt;

    /// <summary>Stopwatch ticks the hook spent on this key, from entry to queueing.</summary>
    public long HookTicks;
}

/// <summary>
/// A fixed ring of 16 paste requests from the hook thread (the only writer) to the paste worker (the only reader).
/// Allocated once; enqueueing never allocates or locks. When it is full the paste is still swallowed, and the
/// dropped count tells the worker to show the "couldn't paste" notice.
/// </summary>
internal sealed class PasteQueue
{
    internal const int Capacity = 16; // a power of two
    private const int Mask = Capacity - 1;

    private readonly PasteRequest[] _items = new PasteRequest[Capacity];
    private int _head; // next slot to write; written by the hook thread only
    private int _tail; // next slot to read; written by the worker only
    private int _dropped;

    /// <summary>Hook thread only. False (and counted as dropped) when the ring is full.</summary>
    public bool TryEnqueue(in PasteRequest request)
    {
        int head = _head;
        if (unchecked(head - Volatile.Read(ref _tail)) >= Capacity)
        {
            Interlocked.Increment(ref _dropped);
            return false;
        }
        _items[head & Mask] = request;
        Volatile.Write(ref _head, unchecked(head + 1));
        return true;
    }

    /// <summary>Worker only.</summary>
    public bool TryDequeue(out PasteRequest request)
    {
        int tail = _tail;
        if (tail == Volatile.Read(ref _head))
        {
            request = default;
            return false;
        }
        request = _items[tail & Mask];
        _items[tail & Mask] = default; // let the snapshot go
        Volatile.Write(ref _tail, unchecked(tail + 1));
        return true;
    }

    /// <summary>How many pastes were dropped since the last call, and resets the count.</summary>
    public int TakeDropped() => Interlocked.Exchange(ref _dropped, 0);
}
