using Ferry.Handoff;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

public class StockPasteRulesTests
{
    [Theory]
    [InlineData(@"C:\a.txt")]
    [InlineData(@"z:\folder\b c.txt")]
    [InlineData(@"C:\")]
    [InlineData(@"\\server\share\a.txt")]
    [InlineData(@"\\server\share")]
    public void Accepts_drive_and_unc_paths(string path) =>
        Assert.True(StockPaste.IsAcceptableDropPath(path));

    [Theory]
    [InlineData("")]
    [InlineData(@"a.txt")]
    [InlineData(@"C:a.txt")]           // drive-relative
    [InlineData(@"\a.txt")]            // root-relative
    [InlineData(@"C:/a.txt")]          // forward slash
    [InlineData(@"C:\a/b.txt")]
    [InlineData(@"//server/share/a")]
    [InlineData(@"\\?\C:\a.txt")]
    [InlineData(@"\\.\C:\a.txt")]
    [InlineData(@"\\.\pipe\x")]
    [InlineData(@"\??\C:\a.txt")]
    [InlineData(@"::{20D04FE0-3AEA-1069-A2D8-08002B30309D}")]
    [InlineData(@"shell:Desktop")]
    [InlineData(@"\\server")]          // no share
    [InlineData(@"\\server\")]
    [InlineData(@"\\\share\a")]        // no server
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume1\a")]
    [InlineData(@"\\server\GlobalRoot\a")]
    [InlineData(@"C:\GLOBALROOT\a")]
    [InlineData(@"C:\a.txt:stream")]   // alternate data stream
    [InlineData(@"1:\a.txt")]
    public void Refuses_anything_else(string path) =>
        Assert.False(StockPaste.IsAcceptableDropPath(path));

    [Theory]
    [InlineData(0u, false)]
    [InlineData(1u, true)]
    [InlineData((uint)HandoffCodec.MaxSources, true)]
    [InlineData((uint)HandoffCodec.MaxSources + 1, false)]
    [InlineData(uint.MaxValue, false)]
    public void Caps_the_file_count(uint count, bool expected) =>
        Assert.Equal(expected, StockPaste.IsAcceptableDropCount(count));

    private static byte[] DropFiles(string list, bool wide, uint? start = null)
    {
        byte[] body = wide ? System.Text.Encoding.Unicode.GetBytes(list) : System.Text.Encoding.ASCII.GetBytes(list);
        byte[] block = new byte[20 + body.Length];
        BitConverter.GetBytes(start ?? 20u).CopyTo(block, 0);
        BitConverter.GetBytes(wide ? 1u : 0u).CopyTo(block, 16);
        body.CopyTo(block, 20);
        return block;
    }

    [Fact]
    public void Accepts_a_complete_wide_file_list() =>
        Assert.True(StockPaste.IsWellFormedDropFiles(DropFiles("C:\\a\0C:\\b\0\0", wide: true)));

    [Fact]
    public void Accepts_a_complete_narrow_file_list() =>
        Assert.True(StockPaste.IsWellFormedDropFiles(DropFiles("C:\\a\0\0", wide: false)));

    [Fact]
    public void Refuses_a_file_list_without_its_end() =>
        Assert.False(StockPaste.IsWellFormedDropFiles(DropFiles("C:\\a\0C:\\b", wide: true)));

    [Fact]
    public void Refuses_a_file_list_that_starts_outside_the_block() =>
        Assert.False(StockPaste.IsWellFormedDropFiles(DropFiles("C:\\a\0\0", wide: true, start: 4096)));

    [Fact]
    public void Refuses_a_file_list_that_starts_inside_the_header() =>
        Assert.False(StockPaste.IsWellFormedDropFiles(DropFiles("C:\\a\0\0", wide: true, start: 4)));

    [Fact]
    public void Refuses_a_block_smaller_than_the_header() =>
        Assert.False(StockPaste.IsWellFormedDropFiles(new byte[12]));

    [Fact]
    public void Clears_clipboard_after_a_finished_move_when_nothing_new_was_copied() =>
        Assert.True(StockPaste.ShouldClearClipboard(move: true, performed: true, aborted: false, sequenceBefore: 5, sequenceNow: 5));

    [Theory]
    [InlineData(false, true, false, 5u, 5u)] // a copy: the user may paste again
    [InlineData(true, false, false, 5u, 5u)] // the move did not run
    [InlineData(true, true, true, 5u, 5u)]   // the user stopped or skipped items
    [InlineData(true, true, false, 5u, 6u)]  // the user copied something new meanwhile
    [InlineData(true, true, false, 0u, 0u)]  // sequence unknown
    public void Keeps_clipboard_otherwise(bool move, bool performed, bool aborted, uint before, uint now) =>
        Assert.False(StockPaste.ShouldClearClipboard(move, performed, aborted, before, now));
}
