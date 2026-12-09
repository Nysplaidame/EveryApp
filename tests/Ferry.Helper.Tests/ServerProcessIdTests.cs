using System.Buffers.Binary;
using Ferry.Helper.Paste;

namespace Ferry.Helper.Tests;

/// <summary>
/// The pure half of the "is this shell window really Explorer's" check: reading the server's process id from a
/// marshaled object reference, and comparing it with the process the hook trusted.
/// </summary>
public class ServerProcessIdTests
{
    private const int IpidOffset = 48;

    private static byte[] ObjRef(ushort pidField, uint signature = 0x574F454D, uint flags = 1, int length = 120)
    {
        byte[] b = new byte[length];
        if (length >= 8)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(b, signature);
            BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(4), flags);
        }
        if (length >= IpidOffset + 6) BinaryPrimitives.WriteUInt16LittleEndian(b.AsSpan(IpidOffset + 4), pidField);
        return b;
    }

    [Fact]
    public void Reads_the_process_id_from_a_standard_reference()
    {
        Assert.True(TargetLookup.TryReadServerProcessId(ObjRef(0x2320), out ushort pid));
        Assert.Equal(0x2320, pid);
    }

    [Fact]
    public void Refuses_a_reference_without_the_signature() =>
        Assert.False(TargetLookup.TryReadServerProcessId(ObjRef(0x2320, signature: 0x41414141), out _));

    [Theory]
    [InlineData(0u)]
    [InlineData(2u)] // handler
    [InlineData(4u)] // custom
    public void Refuses_a_reference_that_is_not_standard(uint flags) =>
        Assert.False(TargetLookup.TryReadServerProcessId(ObjRef(0x2320, flags: flags), out _));

    [Theory]
    [InlineData(0)]
    [InlineData(8)]
    [InlineData(IpidOffset + 15)]
    public void Refuses_a_reference_too_short_to_hold_the_ipid(int length) =>
        Assert.False(TargetLookup.TryReadServerProcessId(ObjRef(0x2320, length: length), out _));

    [Theory]
    [InlineData((ushort)0x2320, 0x2320u, true)]
    [InlineData((ushort)0x2320, 0x2321u, false)]   // another process
    [InlineData((ushort)0x2320, 0x1_2320u, false)] // same low bits, but a large id is written as 0xFFFF
    [InlineData((ushort)0xFFFF, 0x1_2320u, true)]  // a large id can only be matched as 0xFFFF
    [InlineData((ushort)0xFFFF, 0xFFFFu, true)]
    [InlineData((ushort)0xFFFF, 0x2320u, false)]   // a small id must match exactly
    [InlineData((ushort)0, 0u, false)]             // no trusted process: never a match
    public void Matches_only_the_trusted_process(ushort fromIpid, uint trusted, bool expected) =>
        Assert.Equal(expected, TargetLookup.ServerIdMatches(fromIpid, trusted));
}
