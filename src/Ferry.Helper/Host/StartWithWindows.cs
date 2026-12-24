using Microsoft.Win32;

namespace Ferry.Helper.Host;

/// <summary>
/// The "Start with Windows" option: a value named <c>Ferry</c> under the user's own Run key, holding the quoted full
/// path of the running helper. Written or deleted only when the user ticks the menu item.
/// </summary>
internal static class StartWithWindows
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "Ferry";

    /// <summary>The Run value for <paramref name="exePath"/>: the path in quotes, with no arguments.</summary>
    public static string RunValueFor(string exePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        return "\"" + exePath + "\"";
    }

    /// <summary>True when the Run value exists and points at this very helper.</summary>
    public static bool IsOn()
    {
        string? exe = CurrentExe();
        if (exe is null) return false;
        try
        {
            using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RunKey, writable: false);
            return key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames) is string value
                && string.Equals(value, RunValueFor(exe), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>Turns the option on or off. False when the change could not be made.</summary>
    public static bool Set(bool on)
    {
        try
        {
            using RegistryKey? key = Registry.CurrentUser.CreateSubKey(RunKey, writable: true);
            if (key is null) return false;
            if (!on)
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
                return true;
            }

            string? exe = CurrentExe();
            if (exe is null) return false;
            key.SetValue(ValueName, RunValueFor(exe), RegistryValueKind.String);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>The running helper's full path, or null when it is unknown or could not be quoted safely.</summary>
    private static string? CurrentExe()
    {
        string? exe = Environment.ProcessPath;
        return exe is not null && Path.IsPathFullyQualified(exe) && !exe.Contains('"', StringComparison.Ordinal) ? exe : null;
    }
}
