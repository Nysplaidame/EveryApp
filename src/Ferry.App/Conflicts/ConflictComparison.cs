using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using EveryApp.Core.FileSystem;
using EveryApp.Core.Preflight;

namespace Ferry.App.Conflicts;

/// <summary>The one plain sentence that says how the incoming file differs from the one already there.</summary>
[SuppressMessage("Performance", "CA1863:Use CompositeFormat", Justification = "The templates are localizable resources read at run time; this runs once per question.")]
public static class ConflictComparison
{
    /// <summary>Write times closer than this count as the same (FAT keeps only 2-second precision).</summary>
    private static readonly TimeSpan SameAgeWithin = TimeSpan.FromSeconds(2);

    private const double AverageMonthDays = 30.4375;

    public static string Describe(FileEntry incoming, FileEntry existing)
    {
        var timeDifference = incoming.LastWriteTimeUtc - existing.LastWriteTimeUtc;
        var sameAge = timeDifference.Duration() <= SameAgeWithin;
        var sameSize = incoming.Length == existing.Length;
        if (sameAge && sameSize)
        {
            return Strings.ConflictBothSame;
        }

        var age = sameAge
            ? Strings.ConflictSameAge
            : string.Format(
                CultureInfo.InvariantCulture,
                timeDifference > TimeSpan.Zero ? Strings.ConflictNewer : Strings.ConflictOlder,
                AgeText(timeDifference.Duration()));

        var size = sameSize
            ? Strings.ConflictSameSize
            : string.Format(
                CultureInfo.InvariantCulture,
                incoming.Length > existing.Length ? Strings.ConflictBigger : Strings.ConflictSmaller,
                SizeFormat.Format(Math.Abs(incoming.Length - existing.Length)));

        return string.Format(CultureInfo.InvariantCulture, Strings.ConflictSentence, age, size);
    }

    /// <summary>Whole units, rounded down: minutes under 1 hour (at least 1), hours under 1 day, days under 60 days, months (30.4375 days, so a month starts at 60 days) under 24 months, years after.</summary>
    private static string AgeText(TimeSpan span)
    {
        if (span < TimeSpan.FromHours(1))
        {
            return Unit(Math.Max(1, (long)span.TotalMinutes), Strings.ConflictMinute, Strings.ConflictMinutes);
        }

        if (span < TimeSpan.FromDays(1))
        {
            return Unit((long)span.TotalHours, Strings.ConflictHour, Strings.ConflictHours);
        }

        var days = (long)span.TotalDays;
        if (days < 60)
        {
            return Unit(days, Strings.ConflictDay, Strings.ConflictDays);
        }

        var months = (long)(span.TotalDays / AverageMonthDays);
        return months < 24
            ? Unit(months, Strings.ConflictMonth, Strings.ConflictMonths)
            : Unit(months / 12, Strings.ConflictYear, Strings.ConflictYears);
    }

    private static string Unit(long count, string singular, string plural) =>
        string.Format(CultureInfo.InvariantCulture, count == 1 ? singular : plural, count);
}
