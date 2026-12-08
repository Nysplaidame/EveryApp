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

    public static string ConflictSentence => Get(nameof(ConflictSentence));

    public static string ConflictBothSame => Get(nameof(ConflictBothSame));

    public static string ConflictNewer => Get(nameof(ConflictNewer));

    public static string ConflictOlder => Get(nameof(ConflictOlder));

    public static string ConflictSameAge => Get(nameof(ConflictSameAge));

    public static string ConflictBigger => Get(nameof(ConflictBigger));

    public static string ConflictSmaller => Get(nameof(ConflictSmaller));

    public static string ConflictSameSize => Get(nameof(ConflictSameSize));

    public static string ConflictMinute => Get(nameof(ConflictMinute));

    public static string ConflictMinutes => Get(nameof(ConflictMinutes));

    public static string ConflictHour => Get(nameof(ConflictHour));

    public static string ConflictHours => Get(nameof(ConflictHours));

    public static string ConflictDay => Get(nameof(ConflictDay));

    public static string ConflictDays => Get(nameof(ConflictDays));

    public static string ConflictMonth => Get(nameof(ConflictMonth));

    public static string ConflictMonths => Get(nameof(ConflictMonths));

    public static string ConflictYear => Get(nameof(ConflictYear));

    public static string ConflictYears => Get(nameof(ConflictYears));

    public static string ConflictOthersKeepCopying => Get(nameof(ConflictOthersKeepCopying));

    private static string Get(string name) =>
        Manager.GetString(name, CultureInfo.CurrentUICulture) ?? throw new InvalidOperationException($"Missing string resource '{name}'.");
}
