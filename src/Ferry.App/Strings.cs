using System.Globalization;
using System.Resources;

namespace Ferry.App;

/// <summary>User-facing text, kept in Strings.resx.</summary>
internal static class Strings
{
    private static readonly ResourceManager Manager = new("Ferry.App.Strings", typeof(Strings).Assembly);

    public static string ElevatedRefusal => Get(nameof(ElevatedRefusal));

    public static string AppTitle => Get(nameof(AppTitle));

    public static string RefusedBadPath => Get(nameof(RefusedBadPath));

    public static string RefusedSameFolder => Get(nameof(RefusedSameFolder));

    public static string RefusedInsideSource => Get(nameof(RefusedInsideSource));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new InvalidOperationException($"Missing string resource '{name}'.");
}
