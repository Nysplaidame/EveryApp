using System.Globalization;

namespace Ferry.App.Copy;

/// <summary>
/// Numbers for the copy window, the same on every PC whatever its regional settings ("1,248", "141.6 GB", "182 MB/s").
/// Sizes and speeds use decimal units (1 GB = 1,000,000,000 bytes), like the command-line progress line.
/// </summary>
internal static class ProgressText
{
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    private static readonly string[] Units = ["KB", "MB", "GB", "TB", "PB"];

    public static string Count(long count) => count.ToString("N0", Invariant);

    /// <summary>"1.21 GB" under 10 of a unit, "141.6 GB" from 10, "812 bytes" under 1 KB.</summary>
    public static string Size(long bytes)
    {
        if (bytes < 1000)
        {
            return string.Create(Invariant, $"{Math.Max(bytes, 0)} bytes");
        }

        var (value, unit) = Scale(bytes);
        var format = value < 10 ? "0.00" : "0.0";
        if (double.Parse(value.ToString(format, Invariant), Invariant) >= 1000 && unit < Units.Length - 1)
        {
            (value, unit) = (value / 1000, unit + 1);
            format = "0.00";
        }

        return value.ToString(format, Invariant) + " " + Units[unit];
    }

    /// <summary>"182 MB/s", "1.1 GB/s", "640 KB/s".</summary>
    public static string Speed(double bytesPerSecond)
    {
        if (bytesPerSecond < 1000)
        {
            return string.Create(Invariant, $"{Math.Max(bytesPerSecond, 0):0} bytes/s");
        }

        var (value, unit) = Scale(bytesPerSecond);
        var format = value < 10 ? "0.0" : "0";
        if (double.Parse(value.ToString(format, Invariant), Invariant) >= 1000 && unit < Units.Length - 1)
        {
            (value, unit) = (value / 1000, unit + 1);
            format = "0.0";
        }

        return value.ToString(format, Invariant) + " " + Units[unit] + "/s";
    }

    public static string Format(string template, params object[] args) => string.Format(Invariant, template, args);

    private static (double Value, int Unit) Scale(double amount)
    {
        var value = amount / 1000;
        var unit = 0;
        while (value >= 1000 && unit < Units.Length - 1)
        {
            value /= 1000;
            unit++;
        }

        return (value, unit);
    }
}
