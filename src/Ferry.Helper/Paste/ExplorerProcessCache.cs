using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Security;
using Windows.Win32.System.Threading;

namespace Ferry.Helper.Paste;

/// <summary>
/// Says whether the foreground window belongs to the real, non-elevated Explorer (<c>%WINDIR%\explorer.exe</c>).
/// The verdict is remembered for the last (process id, top-level window) pair, so the usual paste key press costs two
/// integer compares: no process is opened and nothing is allocated. The process is looked at again only when the
/// process id or the window changes. A window handle belongs to one process for its whole life, and the verdict
/// is worked out from a single process handle, so a reused process id cannot carry a stale verdict to a new process.
/// Any doubt (cannot open the process, cannot read its image or token) means "not trusted".
/// <para>Only the keyboard hook thread calls this, so there are no locks.</para>
/// </summary>
internal sealed partial class ExplorerProcessCache
{
    private static readonly string ExplorerPath =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");

    private const uint TokenQueryAccess = 0x0008;    // TOKEN_QUERY
    private const int TokenElevationClass = 20;       // TOKEN_INFORMATION_CLASS.TokenElevation
    private const uint ProcessNameWin32 = 0;          // QueryFullProcessImageName: Win32 path format
    private const uint NotElevated = 0;               // TOKEN_ELEVATION.TokenIsElevated
    private const uint WaitTimeout = 0x102;           // WAIT_TIMEOUT
    private const PROCESS_ACCESS_RIGHTS ProcessSynchronize = (PROCESS_ACCESS_RIGHTS)0x0010_0000; // SYNCHRONIZE

    private readonly Func<uint, bool> _evaluate;
    private bool _hasLast;
    private uint _lastPid;
    private nint _lastWindow;
    private bool _lastTrusted;

    public ExplorerProcessCache() : this(Evaluate)
    {
    }

    /// <summary>Test seam: the full check for a process id.</summary>
    internal ExplorerProcessCache(Func<uint, bool> evaluate) => _evaluate = evaluate;

    public bool IsTrusted(uint pid, nint window)
    {
        if (pid == 0) return false;
        if (_hasLast && pid == _lastPid && window == _lastWindow) return _lastTrusted;

        bool trusted = _evaluate(pid);
        _lastPid = pid;
        _lastWindow = window;
        _lastTrusted = trusted;
        _hasLast = true;
        return trusted;
    }

    /// <summary>One <c>OpenProcess</c>: creation time, image path and token are all read from the same handle.</summary>
    private static unsafe bool Evaluate(uint pid)
    {
        HANDLE process;
        try
        {
            process = PInvoke.OpenProcess(PROCESS_ACCESS_RIGHTS.PROCESS_QUERY_LIMITED_INFORMATION | ProcessSynchronize, false, pid);
        }
        catch (Exception)
        {
            return false;
        }
        if (process.IsNull) return false;

        try
        {
            // Proves this handle is a live process (not a leftover id); the image and token below come from the same handle.
            if (!IsRunning((nint)process.Value)) return false;

            // Full image path, compared with %WINDIR%\explorer.exe.
            Span<char> buffer = stackalloc char[1024];
            uint size = (uint)buffer.Length;
            if (!QueryImage((nint)process.Value, buffer, ref size)) return false;
            if (!buffer[..(int)size].Equals(ExplorerPath, StringComparison.OrdinalIgnoreCase)) return false;

            // An elevated Explorer is not trusted: the helper never works across the elevation boundary.
            if (Raw.OpenProcessToken((nint)process.Value, TokenQueryAccess, out nint token) == 0) return false;
            try
            {
                TOKEN_ELEVATION elevation = default;
                if (Raw.GetTokenInformation(token, TokenElevationClass, &elevation,
                        (uint)sizeof(TOKEN_ELEVATION), out _) == 0) return false;
                return elevation.TokenIsElevated == NotElevated;
            }
            finally
            {
                PInvoke.CloseHandle(new HANDLE(token));
            }
        }
        finally
        {
            PInvoke.CloseHandle(process);
        }
    }

    private static unsafe bool QueryImage(nint process, Span<char> buffer, ref uint size)
    {
        fixed (char* p = buffer)
        fixed (uint* sz = &size)
        {
            return Raw.QueryFullProcessImageNameW(process, ProcessNameWin32, p, sz) != 0;
        }
    }

    /// <summary>
    /// True while the process behind <paramref name="process"/> has not ended. A zero-timeout wait on a process handle
    /// times out exactly while it runs. The handle needs SYNCHRONIZE access; anything but a timeout reads as "ended".
    /// </summary>
    internal static bool IsRunning(nint process) => Raw.WaitForSingleObject(process, 0) == WaitTimeout;

    // The generated bindings only offer SafeHandle overloads for these calls. A SafeHandle allocates, and this check
    // runs from the keyboard hook thread, so they are bound by hand on a plain handle value.
    private static unsafe partial class Raw
    {
        [LibraryImport("kernel32.dll")]
        internal static partial uint WaitForSingleObject(nint handle, uint milliseconds);

        [LibraryImport("kernel32.dll")]
        internal static partial int QueryFullProcessImageNameW(nint process, uint flags, char* name, uint* size);

        [LibraryImport("advapi32.dll")]
        internal static partial int OpenProcessToken(nint process, uint access, out nint token);

        [LibraryImport("advapi32.dll")]
        internal static partial int GetTokenInformation(nint token, int infoClass, void* info, uint length, out uint returned);
    }
}
