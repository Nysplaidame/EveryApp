using System.Globalization;
using System.Resources;

namespace Ferry.Helper;

/// <summary>User-facing text, kept in Strings.resx.</summary>
internal static class Strings
{
    private static readonly ResourceManager Manager = new("Ferry.Helper.Strings", typeof(Strings).Assembly);

    public static string ElevatedRefusal => Get(nameof(ElevatedRefusal));

    public static string AppTitle => Get(nameof(AppTitle));

    public static string TrayTooltip => Get(nameof(TrayTooltip));

    public static string MenuCatchPaste => Get(nameof(MenuCatchPaste));

    public static string MenuStartWithWindows => Get(nameof(MenuStartWithWindows));

    public static string MenuExit => Get(nameof(MenuExit));

    public static string NoticeCouldNotPaste => Get(nameof(NoticeCouldNotPaste));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new InvalidOperationException($"Missing string resource '{name}'.");
}
