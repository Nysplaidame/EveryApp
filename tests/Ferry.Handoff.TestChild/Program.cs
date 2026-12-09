using System.Globalization;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using Ferry.Handoff;

namespace Ferry.Handoff.TestChild;

/// <summary>
/// Usage: <c>&lt;mode&gt; [value] --handoff-in &lt;handle&gt; --handoff-out &lt;handle&gt;</c>. The last four arguments are
/// the ones Ferry.App takes; the leading ones pick how this stand-in window behaves.
/// </summary>
internal static partial class Program
{
    private static int Main(string[] args)
    {
        if (args.Length < 5 || args[^4] != "--handoff-in" || args[^2] != "--handoff-out")
        {
            return 2;
        }

        string mode = args[0];
        string? value = args.Length > 5 ? args[1] : null;
        if (mode == "exit")
        {
            return 3;
        }

        using var fromHelper = new AnonymousPipeClientStream(PipeDirection.In, args[^3]);
        using var toHelper = new AnonymousPipeClientStream(PipeDirection.Out, args[^1]);
        HandoffCodec.ReadJob(fromHelper);

        switch (mode)
        {
            case "ready":
                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Ready));
                if (!WaitForGo(fromHelper))
                {
                    return 4;
                }

                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Completed, Complete: true));
                return 0;

            case "refuse":
                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Refused, "test child refused"));
                return 0;

            case "hang":
                // Never replies. Leaves when the helper closes its end; a go (which must never come) leaves a marker.
                if (WaitForGo(fromHelper) && value is not null)
                {
                    File.WriteAllText(value, "go");
                }

                return 0;

            case "ready-then-exit-before-go":
                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Ready));
                return 0;

            case "ready-then-ignore-helper":
                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Ready));
                if (!WaitForGo(fromHelper))
                {
                    return 4;
                }

                // Wait for the helper to close its pipes, then outlive them by 2 s without saying Completed.
                WaitForGo(fromHelper);
                Thread.Sleep(TimeSpan.FromSeconds(2));
                if (value is not null)
                {
                    File.WriteAllText(value, "done");
                }

                return 0;

            case "probe-handle":
                bool present = value is not null
                    && long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long handle)
                    && NativeMethods.GetHandleInformation((nint)handle, out _);
                HandoffCodec.WriteReply(toHelper, new HandoffReply(HandoffReplyKind.Refused, present ? "present" : "absent"));
                return 0;

            default:
                return 2;
        }
    }

    /// <summary>True for a go; false when the pipe closes, breaks or carries anything else.</summary>
    private static bool WaitForGo(Stream fromHelper)
    {
        try
        {
            return HandoffCodec.ReadReply(fromHelper).Kind == HandoffReplyKind.Go;
        }
        catch (Exception ex) when (ex is EndOfStreamException or IOException or HandoffException)
        {
            return false;
        }
    }
}

internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static partial bool GetHandleInformation(nint hObject, out uint lpdwFlags);
}
