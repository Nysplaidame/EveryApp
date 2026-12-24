using System.Diagnostics;
using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Text;
using Ferry.Handoff;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Threading;

namespace Ferry.Helper.Jobs;

/// <summary>
/// Starts the copy window for one job and agrees the hand-off with it: the job goes down one anonymous pipe, the
/// window answers <c>Ready</c> up the other, and the helper answers <c>Go</c>. Writing <c>Go</c> is the commit point:
/// before it the window copies nothing and the helper may fall back to Windows' paste; after it the job is the
/// window's and the helper never pastes.
/// <para>The window inherits only the two pipe ends (<c>PROC_THREAD_ATTRIBUTE_HANDLE_LIST</c>), starts at the
/// helper's own integrity level (no elevation is ever asked for), and is found by full path only (never a search
/// path). Everything the window sends is untrusted.</para>
/// <para><see cref="Launch"/> is synchronous and returns within about the ready timeout, every time.</para>
/// </summary>
internal sealed class JobLauncher
{
    /// <summary>How long a production launch waits for the window's first reply, from process start.</summary>
    internal static readonly TimeSpan DefaultReadyTimeout = TimeSpan.FromSeconds(5);

    internal const string WindowClosedBeforeGo = "window closed before go";

    /// <summary>After a timeout, how long to wait for the killed window's pipes to unblock the exchange thread.</summary>
    private static readonly TimeSpan TimeoutCleanupWait = TimeSpan.FromMilliseconds(250);

    private const int ErrorAccessDenied = 5;

    private readonly string _appPath;
    private readonly TimeSpan _readyTimeout;
    private readonly IReadOnlyList<string> _leadingArguments;

    public JobLauncher(string appPath, TimeSpan readyTimeout)
        : this(appPath, readyTimeout, [])
    {
    }

    /// <summary>Tests only: <paramref name="leadingArguments"/> go before the hand-off arguments (the test child's mode).</summary>
    internal JobLauncher(string appPath, TimeSpan readyTimeout, IReadOnlyList<string> leadingArguments)
    {
        ArgumentNullException.ThrowIfNull(appPath);
        ArgumentNullException.ThrowIfNull(leadingArguments);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(readyTimeout, TimeSpan.Zero);
        _appPath = appPath;
        _readyTimeout = readyTimeout;
        _leadingArguments = leadingArguments;
    }

    /// <summary>Tests only: told the two client pipe handle values just before the window is started.</summary>
    internal Action<nint, nint>? ClientHandlesObserver { get; init; }

    /// <summary>Tests only: runs right after go is written (a throw here must still end as committed).</summary>
    internal Action? AfterGoWritten { get; init; }

    /// <summary>The production launcher: <c>Ferry.App.exe</c> in the helper's own folder.</summary>
    internal static JobLauncher ForFerryApp() =>
        new(Path.Combine(AppContext.BaseDirectory, "Ferry.App.exe"), DefaultReadyTimeout);

    /// <summary>Never throws (beyond a null job). Every pipe and handle is closed, or handed to the completion task.</summary>
    public LaunchResult Launch(HandoffJob job)
    {
        ArgumentNullException.ThrowIfNull(job);
        if (!Path.IsPathFullyQualified(_appPath) || _appPath.Contains('"', StringComparison.Ordinal))
        {
            return FallBack("the copy window's path is not a full path");
        }

        byte[] frame;
        try
        {
            using var buffer = new MemoryStream();
            HandoffCodec.WriteJob(buffer, job);
            frame = buffer.ToArray();
        }
        catch (HandoffException)
        {
            return FallBack("the job could not be sent");
        }

        AnonymousPipeServerStream? toWindow = null;
        AnonymousPipeServerStream? fromWindow = null;
        bool goWritten = false;
        try
        {
            toWindow = new AnonymousPipeServerStream(PipeDirection.Out, HandleInheritability.Inheritable);
            fromWindow = new AnonymousPipeServerStream(PipeDirection.In, HandleInheritability.Inheritable);
            return Run(frame, toWindow, fromWindow, ref goWritten);
        }
        catch (Exception)
        {
            CloseServerEnd(toWindow);
            CloseServerEnd(fromWindow);

            // Once go is written the window owns the job: whatever fails afterwards, the helper must not paste.
            return goWritten
                ? new LaunchResult(LaunchOutcome.Committed, null, Task.FromResult<HandoffReply?>(null))
                : FallBack("the copy window could not be started");
        }
    }

    /// <summary>
    /// Closes our end of a pipe and, first, our copy of the client end. Reading <c>ClientSafePipeHandle</c> marks that
    /// handle as exposed, so disposing the stream alone would leave it open (and inheritable) until the finalizer runs.
    /// </summary>
    private static void CloseServerEnd(AnonymousPipeServerStream? pipe)
    {
        if (pipe is null)
        {
            return;
        }

        try
        {
            pipe.DisposeLocalCopyOfClientHandle();
        }
        catch (Exception)
        {
            // Nothing more can be done; the stream is still disposed below.
        }

        pipe.Dispose();
    }

    private LaunchResult Run(byte[] frame, AnonymousPipeServerStream toWindow, AnonymousPipeServerStream fromWindow, ref bool goWritten)
    {
        bool started;
        PROCESS_INFORMATION process;
        try
        {
            started = TryStart(toWindow, fromWindow, out process);
        }
        finally
        {
            // Started or not (or thrown), our copies of the client ends must not outlive the start: the window has its
            // own, and a failed start must not leave inheritable handles for some later CreateProcess to pick up.
            toWindow.DisposeLocalCopyOfClientHandle();
            fromWindow.DisposeLocalCopyOfClientHandle();
        }

        if (!started)
        {
            toWindow.Dispose();
            fromWindow.Dispose();
            return FallBack("the copy window could not be started");
        }

        // The ready timeout counts from here. The window's pipe ends now live in the window only, so a window that
        // exits closes them and every read below ends.
        var sinceStart = Stopwatch.StartNew();
        try
        {
            // The job write can block on a full pipe and the read blocks until the window answers: both run on their
            // own thread so this one can give up on time.
            Task<Exchange> exchange = Task.Factory.StartNew(
                () => SendJobAndReadReply(frame, toWindow, fromWindow),
                CancellationToken.None,
                TaskCreationOptions.LongRunning,
                TaskScheduler.Default);

            TimeSpan remaining = _readyTimeout - sinceStart.Elapsed;
            if (remaining < TimeSpan.Zero || !exchange.Wait(remaining))
            {
                // No go was written, so the window has copied nothing. Ending it unblocks the exchange thread
                // (its pipe I/O fails) and leaves no window behind.
                _ = PInvoke.TerminateProcess(process.hProcess, 1);
                toWindow.Dispose();
                fromWindow.Dispose();
                _ = exchange.Wait(TimeoutCleanupWait);
                return FallBack("the copy window did not answer in time");
            }

            Exchange result = exchange.Result;
            if (result.Reply is not { } reply)
            {
                toWindow.Dispose();
                fromWindow.Dispose();
                return FallBack(result.Failure);
            }

            if (reply.Kind != HandoffReplyKind.Ready)
            {
                toWindow.Dispose();
                fromWindow.Dispose();
                return FallBack(reply.Kind == HandoffReplyKind.Refused
                    ? reply.Reason ?? "the copy window refused the job"
                    : "the copy window sent an unexpected reply");
            }

            // The commit point. Go is written once, here and nowhere else.
            try
            {
                HandoffCodec.WriteReply(toWindow, new HandoffReply(HandoffReplyKind.Go));
                goWritten = true;
            }
            catch (IOException)
            {
                // The pipe broke, so the window never got go and cannot copy.
                toWindow.Dispose();
                fromWindow.Dispose();
                return FallBack(WindowClosedBeforeGo);
            }

            // From here every path returns Committed (the catch in Launch included): go has been sent.
            AfterGoWritten?.Invoke();

            // Nothing more goes to the window. Closing our end does not stop it: it owns the job now.
            toWindow.Dispose();
            Task<HandoffReply?> completion;
            try
            {
                completion = WaitForCompletionAsync(fromWindow);
            }
            catch (Exception)
            {
                // Still committed: go was written, so the helper must not paste. Only the completion is lost.
                fromWindow.Dispose();
                completion = Task.FromResult<HandoffReply?>(null);
            }

            return new LaunchResult(LaunchOutcome.Committed, null, completion);
        }
        finally
        {
            _ = PInvoke.CloseHandle(process.hThread);
            _ = PInvoke.CloseHandle(process.hProcess);
        }
    }

    private static LaunchResult FallBack(string reason) =>
        new(LaunchOutcome.FallBack, reason, Task.FromResult<HandoffReply?>(null));

    private readonly record struct Exchange(HandoffReply? Reply, string Failure);

    private static Exchange SendJobAndReadReply(byte[] frame, Stream toWindow, Stream fromWindow)
    {
        try
        {
            toWindow.Write(frame);
            toWindow.Flush();
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            return new Exchange(null, "the copy window closed");
        }

        try
        {
            return new Exchange(HandoffCodec.ReadReply(fromWindow), string.Empty);
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or ObjectDisposedException)
        {
            return new Exchange(null, "the copy window closed");
        }
        catch (HandoffException)
        {
            return new Exchange(null, "the copy window sent a bad reply");
        }
    }

    /// <summary>Resolves to the window's <c>Completed</c> reply, or null if the pipe closes or carries anything else. Never throws.</summary>
    private static Task<HandoffReply?> WaitForCompletionAsync(AnonymousPipeServerStream fromWindow) =>
        Task.Factory.StartNew<HandoffReply?>(
            () =>
            {
                try
                {
                    HandoffReply reply = HandoffCodec.ReadReply(fromWindow);
                    return reply.Kind == HandoffReplyKind.Completed ? reply : null;
                }
                catch (Exception)
                {
                    return null;
                }
                finally
                {
                    fromWindow.Dispose();
                }
            },
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

    /// <summary>CreateProcessW with an explicit inherit list: the window gets the two pipe ends and nothing else.</summary>
    private unsafe bool TryStart(AnonymousPipeServerStream toWindow, AnonymousPipeServerStream fromWindow, out PROCESS_INFORMATION process)
    {
        process = default;
        SafeHandle inEnd = toWindow.ClientSafePipeHandle;
        SafeHandle outEnd = fromWindow.ClientSafePipeHandle;
        bool inRef = false;
        bool outRef = false;
        void* attributes = null;
        bool initialized = false;
        try
        {
            inEnd.DangerousAddRef(ref inRef);
            outEnd.DangerousAddRef(ref outRef);
            nint inHandle = inEnd.DangerousGetHandle();
            nint outHandle = outEnd.DangerousGetHandle();
            ClientHandlesObserver?.Invoke(inHandle, outHandle);

            string commandLine = BuildCommandLine(_appPath, _leadingArguments, inHandle, outHandle);

            nuint size = 0;
            _ = PInvoke.InitializeProcThreadAttributeList(default, 1, 0, &size);
            if (size == 0)
            {
                return false;
            }

            attributes = NativeMemory.Alloc(size);
            var list = new LPPROC_THREAD_ATTRIBUTE_LIST(attributes);
            if (!PInvoke.InitializeProcThreadAttributeList(list, 1, 0, &size))
            {
                return false;
            }

            initialized = true;
            nint* handles = stackalloc nint[2] { inHandle, outHandle };
            if (!PInvoke.UpdateProcThreadAttribute(list, 0, PInvoke.PROC_THREAD_ATTRIBUTE_HANDLE_LIST, handles, (nuint)(2 * sizeof(nint)), null, null))
            {
                return false;
            }

            var startup = default(STARTUPINFOEXW);
            startup.StartupInfo.cb = (uint)sizeof(STARTUPINFOEXW);
            startup.lpAttributeList = list;

            char[] commandBuffer = new char[commandLine.Length + 1];
            commandLine.CopyTo(commandBuffer);
            string? directory = Path.GetDirectoryName(_appPath);

            PROCESS_INFORMATION info;
            BOOL started;
            fixed (char* application = _appPath)
            fixed (char* command = commandBuffer)
            fixed (char* currentDirectory = directory)
            {
                // Break away from any job object the helper is in (a scheduler or launcher may close the job, and
                // kill everything in it, when the helper exits): a committed copy must outlive the helper. A job
                // that forbids breakaway refuses with access denied, so try once more without the flag.
                const PROCESS_CREATION_FLAGS Required = PROCESS_CREATION_FLAGS.EXTENDED_STARTUPINFO_PRESENT | PROCESS_CREATION_FLAGS.CREATE_NO_WINDOW;
                started = PInvoke.CreateProcess(application, command, null, null, true, Required | PROCESS_CREATION_FLAGS.CREATE_BREAKAWAY_FROM_JOB, null, currentDirectory, &startup.StartupInfo, &info);
                if (!started && Marshal.GetLastWin32Error() == ErrorAccessDenied)
                {
                    started = PInvoke.CreateProcess(application, command, null, null, true, Required, null, currentDirectory, &startup.StartupInfo, &info);
                }
            }

            if (!started)
            {
                return false;
            }

            process = info;
            return true;
        }
        finally
        {
            if (initialized)
            {
                PInvoke.DeleteProcThreadAttributeList(new LPPROC_THREAD_ATTRIBUTE_LIST(attributes));
            }

            if (attributes is not null)
            {
                NativeMemory.Free(attributes);
            }

            if (outRef)
            {
                outEnd.DangerousRelease();
            }

            if (inRef)
            {
                inEnd.DangerousRelease();
            }
        }
    }

    /// <summary>The app path quoted whole (paths cannot hold quotes), then each argument quoted the way the C runtime splits them.</summary>
    internal static string BuildCommandLine(string appPath, IReadOnlyList<string> leadingArguments, nint handoffIn, nint handoffOut)
    {
        var line = new StringBuilder();
        line.Append('"').Append(appPath).Append('"');
        foreach (string argument in leadingArguments)
        {
            line.Append(' ');
            AppendQuoted(line, argument);
        }

        line.Append(" --handoff-in ").Append(((long)handoffIn).ToString(CultureInfo.InvariantCulture));
        line.Append(" --handoff-out ").Append(((long)handoffOut).ToString(CultureInfo.InvariantCulture));
        return line.ToString();
    }

    private static void AppendQuoted(StringBuilder line, string argument)
    {
        if (argument.Length > 0 && argument.AsSpan().IndexOfAny(" \t\n\v\"") < 0)
        {
            line.Append(argument);
            return;
        }

        line.Append('"');
        int backslashes = 0;
        foreach (char c in argument)
        {
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            line.Append('\\', c == '"' ? (backslashes * 2) + 1 : backslashes);
            line.Append(c);
            backslashes = 0;
        }

        line.Append('\\', backslashes * 2);
        line.Append('"');
    }
}
