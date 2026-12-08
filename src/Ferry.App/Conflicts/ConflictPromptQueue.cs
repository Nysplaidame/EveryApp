using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using EveryApp.Core.FileSystem;
using Ferry.Engine;

namespace Ferry.App.Conflicts;

/// <summary>
/// The engine's file-exists resolver for the window. Up to 8 workers may ask at once; this shows one question at a time
/// (<see cref="Current"/>) and keeps the rest waiting. A worker is never blocked: it awaits a task that <see cref="Answer(ConflictAnswer, bool)"/> completes.
/// Property changes are raised on the context captured when the queue was made (the window's), or directly when there is none.
/// </summary>
[SuppressMessage("Naming", "CA1711:Identifiers should not have incorrect suffix", Justification = "Named for what it is: the queue of file-exists questions.")]
public sealed class ConflictPromptQueue : IConflictResolver, INotifyPropertyChanged
{
    private readonly Func<FileEntry, string> _keepBothName;
    private readonly SynchronizationContext? _context;
    private readonly object _gate = new();
    private readonly List<Pending> _waiting = [];
    private Pending? _current;
    private ConflictRule? _forAll;

    /// <summary>Uses the engine's own naming ("name (2).ext", the first free one) for the Keep both name.</summary>
    public ConflictPromptQueue(IFileSystem fs, SynchronizationContext? context = null)
        : this(existing => KeepBothNameFor(fs, existing), context)
    {
    }

    public ConflictPromptQueue(Func<FileEntry, string> keepBothName, SynchronizationContext? context = null)
    {
        _keepBothName = keepBothName;
        _context = context ?? SynchronizationContext.Current;
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>The question being shown, or null when there is none.</summary>
    public ConflictPrompt? Current
    {
        get
        {
            lock (_gate)
            {
                return _current?.Prompt;
            }
        }
    }

    /// <summary>How many more are queued behind <see cref="Current"/> (the "(N more)" text, hidden at 0).</summary>
    public int WaitingCount
    {
        get
        {
            lock (_gate)
            {
                return _waiting.Count;
            }
        }
    }

    public async ValueTask<ConflictRule> ResolveAsync(FileEntry source, FileEntry existing, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (_forAll is { } known)
            {
                return known;
            }
        }

        var pending = new Pending(new ConflictPrompt(source, existing, _keepBothName(existing)));
        var advanced = false;
        lock (_gate)
        {
            if (_forAll is { } known)
            {
                return known;
            }

            if (_current is null)
            {
                _current = pending;
                advanced = true;
            }
            else
            {
                _waiting.Add(pending);
            }
        }

        RaiseChanged(advanced);

        using var registration = ct.Register(() => Cancel(pending, ct));
        return await pending.Completion.Task.ConfigureAwait(false);
    }

    /// <summary>Applies the person's choice to <see cref="Current"/>; with <paramref name="applyToAll"/> also to every waiting and later question.</summary>
    public void Answer(ConflictAnswer answer, bool applyToAll) => AnswerCore(null, answer, applyToAll);

    /// <summary>
    /// Like <see cref="Answer(ConflictAnswer, bool)"/>, but only when <paramref name="expected"/> is still <see cref="Current"/>: a click meant
    /// for a question that has already gone (answered, or cancelled) never answers the next one.
    /// </summary>
    public void Answer(ConflictPrompt expected, ConflictAnswer answer, bool applyToAll)
    {
        ArgumentNullException.ThrowIfNull(expected);
        AnswerCore(expected, answer, applyToAll);
    }

    private void AnswerCore(ConflictPrompt? expected, ConflictAnswer answer, bool applyToAll)
    {
        var rule = answer switch
        {
            ConflictAnswer.Replace => ConflictRule.Overwrite,
            ConflictAnswer.Skip => ConflictRule.Skip,
            ConflictAnswer.KeepBoth => ConflictRule.KeepBoth,
            _ => throw new ArgumentOutOfRangeException(nameof(answer)),
        };

        lock (_gate)
        {
            if (_current is null || (expected is not null && !ReferenceEquals(_current.Prompt, expected)))
            {
                return;
            }

            _current.Completion.TrySetResult(rule);
            if (applyToAll)
            {
                _forAll = rule;
                foreach (var waiting in _waiting)
                {
                    waiting.Completion.TrySetResult(rule);
                }

                _waiting.Clear();
                _current = null;
            }
            else
            {
                Advance();
            }
        }

        RaiseChanged(true);
    }

    private void Cancel(Pending pending, CancellationToken ct)
    {
        var changed = false;
        lock (_gate)
        {
            if (!pending.Completion.TrySetCanceled(ct))
            {
                return; // already answered
            }

            if (ReferenceEquals(_current, pending))
            {
                Advance();
            }
            else
            {
                _waiting.Remove(pending);
            }

            changed = true;
        }

        if (changed)
        {
            RaiseChanged(true);
        }
    }

    /// <summary>Makes the next waiting question the current one. Call with the lock held.</summary>
    private void Advance()
    {
        if (_waiting.Count == 0)
        {
            _current = null;
            return;
        }

        _current = _waiting[0];
        _waiting.RemoveAt(0);
    }

    private void RaiseChanged(bool currentToo)
    {
        if (currentToo)
        {
            Raise(nameof(Current));
        }

        Raise(nameof(WaitingCount));
    }

    private void Raise(string name)
    {
        void Fire() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (_context is null)
        {
            Fire();
        }
        else
        {
            _context.Post(static state => ((Action)state!)(), (Action)Fire);
        }
    }

    private static string KeepBothNameFor(IFileSystem fs, FileEntry existing) =>
        Path.GetFileName(NameAllocator.NextFreeName(fs, existing.FullPath) ?? existing.FullPath);

    private sealed class Pending(ConflictPrompt prompt)
    {
        public ConflictPrompt Prompt { get; } = prompt;

        public TaskCompletionSource<ConflictRule> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
