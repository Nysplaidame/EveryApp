using Ferry.Helper.Host;
using Ferry.Helper.Jobs;
using Ferry.Helper.Paste;
using Microsoft.Win32.SafeHandles;
using Windows.Win32;
using Windows.Win32.Security;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Ferry.Helper;

/// <summary>
/// The Ferry tray helper. Threads: this one (tray icon and menu), the keyboard hook, the paste worker (STA), the
/// clipboard watcher and the log writer.
/// </summary>
internal static class Program
{
    private const string MutexName = @"Local\EveryApp.Ferry.Helper";

    private static HelperLog? s_log;

    private static int Main()
    {
        if (IsElevated())
        {
            // The helper never works across the elevation boundary, and there is no way round this.
            PInvoke.MessageBox(default, Strings.ElevatedRefusal, Strings.AppTitle, MESSAGEBOX_STYLE.MB_OK | MESSAGEBOX_STYLE.MB_ICONWARNING);
            return 1;
        }

        using var mutex = new Mutex(initiallyOwned: true, MutexName, out bool createdNew);
        if (!createdNew) return 0; // already running: leave quietly

        using HelperLog log = HelperLog.Start();
        s_log = log;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        log.Info("helper started");

        ClipboardWatcher? watcher = null;
        TrayIcon? tray = null;
        PasteCoordinator? worker = null;
        HookThread? hook = null;
        try
        {
            var switches = new PasteSwitches();
            var queue = new PasteQueue();
            watcher = new ClipboardWatcher();
            tray = new TrayIcon(switches, log);
            TrayIcon trayForNotices = tray;
            var launcher = new JobLauncher(Path.Combine(AppContext.BaseDirectory, "Ferry.App.exe"), TimeSpan.FromSeconds(5));
            worker = new PasteCoordinator(queue, switches, launcher, trayForNotices.ShowCouldNotPaste, log);
            hook = new HookThread(watcher, queue, switches, worker, log);

            TrayIcon.Run(); // until Exit
            return 0;
        }
        catch (Exception ex)
        {
            log.Error("helper could not start", ex);
            return 1;
        }
        finally
        {
            // Unhook first, so no key is held up while the rest closes.
            hook?.Dispose();
            watcher?.Dispose();
            tray?.Dispose();
            worker?.Dispose();
            log.Info("helper stopped");
            mutex.ReleaseMutex();
        }
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        HookThread.EmergencyUnhook();
        HelperLog? log = s_log;
        if (log is null) return;
        log.Error("unhandled error", e.ExceptionObject as Exception);
        log.FlushNow();
    }

    /// <summary>True when this process runs with an elevated (administrator) token. If the token cannot be read, the helper refuses too (it can always read its own token, so this never bites in practice).</summary>
    private static unsafe bool IsElevated()
    {
        try
        {
            using SafeFileHandle process = new(PInvoke.GetCurrentProcess(), ownsHandle: false);
            if (!PInvoke.OpenProcessToken(process, TOKEN_ACCESS_MASK.TOKEN_QUERY, out SafeFileHandle token)) return true;
            using (token)
            {
                TOKEN_ELEVATION elevation = default;
                if (!PInvoke.GetTokenInformation(token, TOKEN_INFORMATION_CLASS.TokenElevation, &elevation, (uint)sizeof(TOKEN_ELEVATION), out _)) return true;
                return elevation.TokenIsElevated != 0;
            }
        }
        catch (Exception)
        {
            return true;
        }
    }
}
