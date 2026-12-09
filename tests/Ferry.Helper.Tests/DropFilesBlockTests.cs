using System.Text;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

/// <summary>
/// The CF_HDROP check that both the clipboard snapshot and Windows' paste run before handing a block to
/// DragQueryFile. Any process can put a block on the clipboard, so every one of these must be refused.
/// </summary>
public class DropFilesBlockTests
{
    private const int HeaderSize = 20;

    private static byte[] Block(string list, bool wide, uint? start = null, int extra = 0)
    {
        byte[] body = wide ? Encoding.Unicode.GetBytes(list) : Encoding.ASCII.GetBytes(list);
        byte[] block = new byte[HeaderSize + body.Length + extra];
        BitConverter.GetBytes(start ?? HeaderSize).CopyTo(block, 0);
        BitConverter.GetBytes(wide ? 1u : 0u).CopyTo(block, 16);
        body.CopyTo(block, HeaderSize);
        return block;
    }

    [Fact]
    public void A_proper_wide_list_is_accepted() =>
        Assert.True(DropFilesBlock.IsWellFormed(Block("C:\\a\0C:\\b\0\0", wide: true)));

    [Fact]
    public void A_proper_narrow_list_is_accepted() =>
        Assert.True(DropFilesBlock.IsWellFormed(Block("C:\\a\0\0", wide: false)));

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(12)]
    [InlineData(19)]
    public void A_block_under_the_header_size_is_refused(int size) =>
        Assert.False(DropFilesBlock.IsWellFormed(new byte[size]));

    [Theory]
    [InlineData(0u)]           // inside the header
    [InlineData(19u)]          // inside the header
    [InlineData(4096u)]        // past the end
    [InlineData(0x7FFF_FFFFu)] // far past the end
    [InlineData(0x8000_0000u)] // negative as a signed offset
    [InlineData(uint.MaxValue)]
    public void A_list_start_outside_the_block_is_refused(uint start) =>
        Assert.False(DropFilesBlock.IsWellFormed(Block("C:\\a\0\0", wide: true, start: start)));

    [Fact]
    public void A_list_start_exactly_at_the_end_is_refused()
    {
        byte[] block = Block("C:\\a\0\0", wide: true);
        BitConverter.GetBytes((uint)block.Length).CopyTo(block, 0);
        Assert.False(DropFilesBlock.IsWellFormed(block));
    }

    [Theory]
    [InlineData("C:\\a\0C:\\b", true)]  // no end at all
    [InlineData("C:\\a\0", true)]       // a single null only
    [InlineData("C:\\a", false)]
    [InlineData("C:\\a\0", false)]
    public void A_list_without_a_double_null_end_is_refused(string list, bool wide) =>
        Assert.False(DropFilesBlock.IsWellFormed(Block(list, wide)));

    [Fact]
    public void A_wide_list_whose_end_is_split_across_characters_is_refused()
    {
        // Bytes "a\0" "\0b": two zero bytes in a row, but not two zero UTF-16 characters.
        byte[] block = new byte[HeaderSize + 6];
        BitConverter.GetBytes((uint)HeaderSize).CopyTo(block, 0);
        BitConverter.GetBytes(1u).CopyTo(block, 16);
        block[20] = (byte)'a'; block[21] = 0; block[22] = 0; block[23] = (byte)'b'; block[24] = (byte)'c'; block[25] = 0;
        Assert.False(DropFilesBlock.IsWellFormed(block));
    }

    [Fact]
    public void A_wide_list_with_an_odd_trailing_byte_is_refused()
    {
        byte[] block = Block("C:\\a\0", wide: true, extra: 1); // a lone trailing zero byte is not a character
        Assert.False(DropFilesBlock.IsWellFormed(block));
    }
}
