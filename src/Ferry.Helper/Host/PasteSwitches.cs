namespace Ferry.Helper.Host;

/// <summary>
/// The two switches the keyboard hook reads on every paste key: "Catch Ctrl+V" (set from the tray) and "let the next
/// paste go to Windows" (set by the paste worker after a notice). Plain volatile fields: the hook never locks.
/// </summary>
internal sealed class PasteSwitches
{
    private volatile bool _catchingOn = true;
    private volatile int _bypassUntil; // Environment.TickCount deadline; 0 = none

    /// <summary>The tray's "Catch Ctrl+V in File Explorer" item. On by default.</summary>
    public bool CatchingOn
    {
        get => _catchingOn;
        set => _catchingOn = value;
    }

    /// <summary>Lets the next paste chord through to Windows, if it comes within <paramref name="forMs"/>.</summary>
    public void SetBypassOnce(int forMs)
    {
        int deadline = unchecked(Environment.TickCount + forMs);
        _bypassUntil = deadline == 0 ? 1 : deadline;
    }

    /// <summary>True while a bypass is waiting to be used. Allocation-free; safe from the hook.</summary>
    public bool BypassActive(int now)
    {
        int deadline = _bypassUntil;
        return deadline != 0 && unchecked(deadline - now) > 0;
    }

    /// <summary>The bypass has been used (or has run out).</summary>
    public void ClearBypass() => _bypassUntil = 0;
}
