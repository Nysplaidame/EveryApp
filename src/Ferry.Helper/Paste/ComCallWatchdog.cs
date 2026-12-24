using Windows.Win32;

namespace Ferry.Helper.Paste;

/// <summary>
/// Stops this thread waiting forever on another process. While it is alive, outgoing COM calls from this thread can be
/// cancelled; once the time limit passes it cancels the pending call (<c>CoCancelCall</c>), and keeps doing so every
/// half second until it is disposed, so every later cross-process call fails fast too. A cancelled call fails with
/// <c>RPC_E_CALL_CANCELED</c>, which the caller treats like any other failure.
/// <para>Create and dispose it on the same thread, around the calls that reach Explorer or the clipboard owner.</para>
/// </summary>
internal sealed class ComCallWatchdog : IDisposable
{
    private static readonly TimeSpan RepeatEvery = TimeSpan.FromMilliseconds(500);

    private readonly Lock _gate = new();
    private readonly uint _threadId;
    private readonly bool _enabled;
    private readonly Timer _timer;
    private bool _armed = true;
    private volatile bool _expired; // set on a timer thread, read on the owning thread

    public ComCallWatchdog(TimeSpan limit)
    {
        _threadId = PInvoke.GetCurrentThreadId();
        _enabled = PInvoke.CoEnableCallCancellation().Succeeded;
        _timer = new Timer(static s => ((ComCallWatchdog)s!).Fire(), this, limit, RepeatEvery);
    }

    /// <summary>True once the time limit has passed.</summary>
    public bool Expired => _expired;

    public void Dispose()
    {
        // After this lock no cancel can be sent, so a later, unrelated call on this thread is never cancelled.
        lock (_gate) _armed = false;
        _timer.Dispose();
        if (_enabled) PInvoke.CoDisableCallCancellation();
    }

    private void Fire()
    {
        lock (_gate)
        {
            if (!_armed) return;
            _expired = true;
            if (_enabled) PInvoke.CoCancelCall(_threadId, 0); // no call pending is fine: it just reports that
        }
    }
}
