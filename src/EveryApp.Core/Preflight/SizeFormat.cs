using System.Globalization;

namespace EveryApp.Core.Preflight;

/// <summary>The one place file sizes become text ("230 MB", "1.2 MB", "4 KB").</summary>
public static class SizeFormat
{
    /// <summary>Binary units shown with the usual names (1 GB = 1024 MB), as Windows does.</summary>
    public static string Format(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB", "PB"];
        double value = Math.Max(bytes, 0);
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        if (unit == 0)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{bytes} bytes");
        }

        // 1023.99 KB would round to "1024 KB": show it as the next unit instead.
        if (Math.Round(value, MidpointRounding.AwayFromZero) >= 1024 && unit < units.Length - 1)
        {
            value /= 1024;
            unit++;
        }

        var number = value >= 10 ? value.ToString("0", CultureInfo.InvariantCulture) : value.ToString("0.#", CultureInfo.InvariantCulture);
        return number + " " + units[unit];
    }
}
