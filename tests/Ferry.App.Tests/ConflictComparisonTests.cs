using EveryApp.Core.FileSystem;
using Ferry.App.Conflicts;

namespace Ferry.App.Tests;

public class ConflictComparisonTests
{
    private const long KB = 1024;
    private const long MB = 1024 * KB;
    private static readonly DateTime Base = new(2026, 6, 1, 12, 0, 0, DateTimeKind.Utc);

    private static FileEntry Entry(long length, DateTime written) =>
        new("f.txt", length, FileAttributes.Normal, written, written, false, 0, 0);

    [Theory]
    [InlineData(230 * MB + 100 * MB, 100 * MB, 13 * 31, "The one you're copying is newer (by 13 months) and 230 MB bigger.")]
    [InlineData(1 * MB, 1 * MB + 1258291, -2, "The one you're copying is older (by 2 days) and 1.2 MB smaller.")]
    public void Describes_age_and_size(long incomingLength, long existingLength, int daysNewer, string expected)
    {
        var existing = Entry(existingLength, Base);
        var incoming = Entry(incomingLength, Base.AddDays(daysNewer));
        Assert.Equal(expected, ConflictComparison.Describe(incoming, existing));
    }

    [Fact]
    public void Describes_same_size()
    {
        var existing = Entry(100, Base);
        var incoming = Entry(100, Base.AddHours(3));
        Assert.Equal("The one you're copying is newer (by 3 hours) and the same size.", ConflictComparison.Describe(incoming, existing));
    }

    [Fact]
    public void Describes_same_date()
    {
        var existing = Entry(100, Base);
        var incoming = Entry(100 + 4 * KB, Base.AddSeconds(2)); // FAT keeps 2-second precision
        Assert.Equal("The one you're copying is the same age and 4 KB bigger.", ConflictComparison.Describe(incoming, existing));
    }

    [Fact]
    public void Describes_both_the_same()
    {
        Assert.Equal("Both files have the same size and date.", ConflictComparison.Describe(Entry(5, Base), Entry(5, Base.AddSeconds(-1))));
    }

    [Fact]
    public void Uses_singular_units()
    {
        var existing = Entry(1, Base);
        Assert.Contains("(by 1 day)", ConflictComparison.Describe(Entry(1, Base.AddDays(1)), existing));
        Assert.Contains("(by 1 month)", ConflictComparison.Describe(Entry(1, Base.AddDays(60)), existing));
        Assert.Contains("(by 1 hour)", ConflictComparison.Describe(Entry(1, Base.AddHours(1)), existing));
        Assert.Contains("(by 1 minute)", ConflictComparison.Describe(Entry(1, Base.AddMinutes(1)), existing));
        Assert.Contains("(by 2 years)", ConflictComparison.Describe(Entry(1, Base.AddDays(731)), existing));
    }

    [Theory]
    [InlineData(59 * 60, "by 59 minutes")]
    [InlineData(3600, "by 1 hour")]
    [InlineData(24 * 3600 - 1, "by 23 hours")]
    [InlineData(24 * 3600, "by 1 day")]
    [InlineData(59 * 86400, "by 59 days")]
    [InlineData(60 * 86400, "by 1 month")]
    [InlineData(91 * 86400, "by 2 months")]
    [InlineData(719 * 86400, "by 23 months")]
    [InlineData(730 * 86400, "by 23 months")]
    [InlineData(731 * 86400, "by 2 years")]
    [InlineData(10, "by 1 minute")]
    public void Picks_age_units_and_floors(int seconds, string expected)
    {
        var text = ConflictComparison.Describe(Entry(1, Base.AddSeconds(-seconds)), Entry(1, Base));
        Assert.Contains("older (" + expected + ")", text);
    }
}
