using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace Ferry.Helper.Paste;

/// <summary>
/// Says whether a process id belongs to the real, non-elevated Explorer (<c>%WINDIR%\explorer.exe</c>). The answer is
/// cached per process id together with the process creation time, so a reused id is looked at again.
/// Any doubt (cannot open the process, cannot read its image or token) means "not trusted".
/// </summary>
internal sealed class ExplorerProcessCache
{
    private const int MaxEntries = 256;

    private static readonly string ExplorerPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private readonly Func<uint, ulong?> _creationTime;
    private readonly Func<uint, bool> _evaluate;
    private readonly Dictionary<uint, (ulong Created, bool Trusted)> _cache = [];
    private readonly object _gate = new();

    public ExplorerProcessCache() : this(CreationTimeOf, Evaluate)
    {
    }

    /// <summary>Test seam: the process creation time (null = cannot open) and the full check.</summary>
    internal ExplorerProcessCache(Func<uint, ulong?> creationTime, Func<uint, bool> evaluate)
    {
        _creationTime = creationTime;
        _evaluate = evaluate;
    }

    public bool IsTrusted(uint pid)
    {
        if (pid == 0) return false;
        ulong? created = _creationTime(pid);
        if (created is null) return false;

        lock (_gate)
        {
            if (_cache.TryGetValue(pid, out var hit) && hit.Created == created.Value) return hit.Trusted;
        }

        bool trusted = _evaluate(pid);
        lock (_gate)
        {
            if (_cache.Count >= MaxEntries) _cache.Clear();
            _cache[pid] = (created.Value, trusted);
        }
        return trusted;
    }

    private static unsafe ulong? CreationTimeOf(uint pid)
    {
        using SafeFileHandle? process = OpenLimited(pid);
        if (process is null) return null;
        if (!PInvoke.GetProcessTimes(process, out var created, out _, out _, out _)) return null;
        return ((ulong)(uint)created.dwHighDateTime << 32) | (uint)created.dwLowDateTime;
    }

    private static unsafe bool Evaluate(uint pid)
    {
        using SafeFileHandle? process = OpenLimited(pid);
        if (process is null) return false;

        // Full image path, compared with %WINDIR%\explorer.exe.
        Span<char> buffer = stackalloc char[1024];
        uint size = (uint)buffer.Length;
        if (!PInvoke.QueryFullProcessImageName(process, PROCESS_NAME_FORMAT.PROCESS_NAME_WIN32, buffer, ref size)) return false;
        if (!buffer[..(int)size].Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase)) return false;

        // An elevated Explorer is not trusted: the helper never works across the elevation boundary.
        if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out SafeFileHandle token)) return false;
        using (token)
        {
            TOKEN_ELEVATION elevation = default;
            if (!PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, &elevation,
                    (uint)sizeof(TOKEN_ELEVATION), out _)) return false;
            return elevation.TokenIsElevated == 0;
        }
    }

    /// <summary>Opens a process for limited queries. Null when it cannot be opened.</summary>
    private static SafeFileHandle? OpenLimited(uint pid)
    {
        try
        {
            SafeFileHandle h = PInvoke.OpenProcess_SafeHandle(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (!h.IsInvalid) return h;
            h.Dispose();
        }
        catch (Exception)
        {
            // fall through: not openable
        }
        return null;
    }
}
