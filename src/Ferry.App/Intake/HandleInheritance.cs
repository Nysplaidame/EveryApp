using System.Globalization;
using System.Runtime.InteropServices;

namespace Ferry.App.Intake;

/// <summary>
/// Makes an inherited handle non-inheritable. The window starts explorer.exe for its "open folder" button, and starting a process
/// passes on every inheritable handle, so the two pipe ends to the helper are cleared as soon as they are known.
/// </summary>
internal static partial class HandleInheritance
{
    private const uint HandleFlagInherit = 1;

    /// <summary>False when <paramref name="decimalHandle"/> is not a number or the system refuses.</summary>
    internal static bool TryClear(string decimalHandle)
    {
        if (!ulong.TryParse(decimalHandle, NumberStyles.None, CultureInfo.InvariantCulture, out ulong value) || value == 0 || value > long.MaxValue)
        {
            return false;
        }

        return TryClear((nint)(long)value);
    }

    internal static bool TryClear(nint handle) => SetHandleInformation(handle, HandleFlagInherit, 0) != 0;

    /// <summary>True when the handle can still be inherited by a child process. For tests.</summary>
    internal static bool IsInheritable(nint handle) => GetHandleInformation(handle, out uint flags) != 0 && (flags & HandleFlagInherit) != 0;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int SetHandleInformation(nint handle, uint mask, uint flags);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial int GetHandleInformation(nint handle, out uint flags);
}
