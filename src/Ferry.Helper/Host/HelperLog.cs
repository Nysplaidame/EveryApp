using System.Collections.Concurrent;
using System.Globalization;
using System.Text;

namespace Ferry.Helper.Host;

/// <summary>
/// The helper's log: one file a day, <c>%LOCALAPPDATA%\EveryApp\Ferry\logs\helper-YYYYMMDD.log</c>, kept for 7 days.
/// Callers hand over a line and return at once; a background thread does the file writing, so a slow disk can never
/// hold up the keyboard hook thread. Never called from inside the hook callback.
/// <para>What goes in: decisions, timings, item counts and error types. Never a path: a path can name a person or a
/// project. Never an exception's message either, since those often hold paths.</para>
/// <para>EveryApp.Core's <c>LogSetup</c> is not used: it brings Serilog and the rest of Core into a Native AOT
/// helper that must stay small.</para>
/// </summary>
internal sealed class HelperLog : IDisposable
{
    private const int DaysKept = 7;
    private const int MaxQueued = 1000; // a runaway caller cannot grow memory without limit

    private readonly string _directory;
    private readonly ConcurrentQueue<string> _lines = new();
    private readonly AutoResetEvent _wake = new(false);
    private readonly Thread _thread;
    private volatile bool _stopping;
    private int _queued;
    private StreamWriter? _writer;
    private string? _writerDay;

    private HelperLog(string directory)
    {
        _directory = directory;
        _thread = new Thread(Run) { IsBackground = true, Name = "Ferry helper log", Priority = ThreadPriority.BelowNormal };
        _thread.Start();
    }

    /// <summary>The log folder.</summary>
    internal static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EveryApp", "Ferry", "logs");

    /// <summary>Starts the log and deletes files older than 7 days. Never throws: a log that cannot write just drops lines.</summary>
    public static HelperLog Start() => new(DefaultDirectory);

    /// <summary>Tests: a log that writes into <paramref name="directory"/>.</summary>
    internal static HelperLog StartIn(string directory) => new(directory);

    /// <summary>Queues one line. Thread-safe; returns at once.</summary>
    public void Info(string message) => Enqueue("INF", message);

    /// <summary>Queues an error line: the exception's type and HRESULT, never its message.</summary>
    public void Error(string what, Exception? ex = null) =>
        Enqueue("ERR", ex is null ? what : what + ": " + Describe(ex));

    /// <summary>An exception as type, HRESULT and stack (no message, so no paths).</summary>
    internal static string Describe(Exception ex) =>
        string.Create(CultureInfo.InvariantCulture, $"{ex.GetType().Name} 0x{ex.HResult:X8}{Environment.NewLine}{ex.StackTrace}");

    public void Dispose()
    {
        if (_stopping) return;
        _stopping = true;
        _wake.Set();
        _thread.Join(TimeSpan.FromSeconds(2));
    }

    /// <summary>Writes whatever is queued now, on the calling thread. For a crash, when the process may end next.</summary>
    public void FlushNow()
    {
        lock (_lines) Drain();
    }

    private void Enqueue(string level, string message)
    {
        if (_stopping) return;
        if (Interlocked.Increment(ref _queued) > MaxQueued)
        {
            Interlocked.Decrement(ref _queued);
            return;
        }
        _lines.Enqueue(string.Create(CultureInfo.InvariantCulture, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {level} {message}"));
        _wake.Set();
    }

    private void Run()
    {
        try
        {
            DeleteOldFiles();
        }
        catch (Exception)
        {
            // Old logs that cannot be deleted are left for next time.
        }

        while (!_stopping)
        {
            _wake.WaitOne();
            lock (_lines) Drain();
        }
        lock (_lines)
        {
            Drain();
            _writer?.Dispose();
            _writer = null;
        }
    }

    private void Drain()
    {
        bool wrote = false;
        while (_lines.TryDequeue(out string? line))
        {
            Interlocked.Decrement(ref _queued);
            try
            {
                StreamWriter? writer = WriterForToday();
                if (writer is null) continue;
                writer.WriteLine(line);
                wrote = true;
            }
            catch (Exception)
            {
                // A full or locked disk loses the line, never the helper.
                _writer?.Dispose();
                _writer = null;
            }
        }
        if (wrote)
        {
            try { _writer?.Flush(); }
            catch (Exception) { _writer = null; }
        }
    }

    private StreamWriter? WriterForToday()
    {
        string day = DateTime.Now.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        if (_writer is not null && day == _writerDay) return _writer;

        _writer?.Dispose();
        _writer = null;
        Directory.CreateDirectory(_directory);
        var stream = new FileStream(
            Path.Combine(_directory, "helper-" + day + ".log"),
            FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        _writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: false)) { AutoFlush = false };
        _writerDay = day;
        return _writer;
    }

    private void DeleteOldFiles()
    {
        if (!Directory.Exists(_directory)) return;
        DateTime oldest = DateTime.Now.Date.AddDays(-(DaysKept - 1));
        foreach (string file in Directory.EnumerateFiles(_directory, "helper-*.log"))
        {
            if (IsOlderThan(Path.GetFileName(file), oldest))
            {
                try { File.Delete(file); }
                catch (Exception) { /* in use or gone: next start tries again */ }
            }
        }
    }

    /// <summary>True for <c>helper-YYYYMMDD.log</c> names dated before <paramref name="oldestKept"/>. Other names are left alone.</summary>
    internal static bool IsOlderThan(string fileName, DateTime oldestKept)
    {
        const string Prefix = "helper-";
        const string Suffix = ".log";
        if (!fileName.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase)
            || !fileName.EndsWith(Suffix, StringComparison.OrdinalIgnoreCase)) return false;
        ReadOnlySpan<char> stamp = fileName.AsSpan(Prefix.Length, fileName.Length - Prefix.Length - Suffix.Length);
        return DateTime.TryParseExact(stamp, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime date)
            && date < oldestKept;
    }
}
