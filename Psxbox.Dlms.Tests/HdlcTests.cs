using System.Text;
using Psxbox.Dlms.Hdlc;
using static Psxbox.Dlms.Tests.Hex;

namespace Psxbox.Dlms.Tests;

public class HdlcCrcTests
{
    [Fact]
    public void Crc16X25_CheckValue()
        => Assert.Equal(0x906E, HdlcCrc.Compute(Encoding.ASCII.GetBytes("123456789")));

    [Fact]
    public void Verify_DetectsCorruption()
    {
        var body = B("A0 07 03 21 93 0F 01");
        Assert.True(HdlcCrc.Verify(body));
        body[3] ^= 0x01;
        Assert.False(HdlcCrc.Verify(body));
    }
}

public class HdlcAddressTests
{
    [Theory]
    [InlineData(1, 0, 1, "03")]
    [InlineData(1, 17, 2, "02 23")]
    [InlineData(1, 0x3FFF, 4, "00 02 FE FF")]
    [InlineData(1, 12345, 4, "00 02 C0 73")]
    public void Encode(int upper, int lower, int size, string expected)
        => Assert.Equal(B(expected), new HdlcServerAddress(upper, lower, size).Encode());

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 17, 2)]
    [InlineData(1, 12345, 4)]
    [InlineData(0x3FFF, 0x3FFF, 4)]
    public void Decode_RoundTrip(int upper, int lower, int size)
    {
        var a = new HdlcServerAddress(upper, lower, size);
        Assert.Equal(a, HdlcServerAddress.Decode(a.Encode()));
    }

    [Theory]
    [InlineData(0, 1, 1, 0, 1)]       // logical 0 → bitta bayt
    [InlineData(1, 17, 1, 17, 2)]     // ikkalasi ≤ 127 → 2 bayt
    [InlineData(1, 54321 % 16384, 1, 54321 % 16384, 4)] // physical > 127 → 4 bayt
    public void FromLogicalPhysical(int logical, int physical, int upper, int lower, int size)
        => Assert.Equal(new HdlcServerAddress(upper, lower, size), HdlcServerAddress.FromLogicalPhysical(logical, physical));

    [Fact]
    public void Encode_OutOfRange_Throws()
        => Assert.Throws<ArgumentOutOfRangeException>(() => new HdlcServerAddress(1, 200, 2).Encode());
}

public class HdlcFrameTests
{
    [Fact]
    public void Snrm_MatchesPublishedExample()
    {
        // Client 16 (0x21) → server 1 (0x03), SNRM, parametrsiz
        var frame = new HdlcFrame { Destination = [0x03], Source = [0x21], Control = HdlcFrame.SnrmControl };
        Assert.Equal(B("7E A0 07 03 21 93 0F 01 7E"), frame.Encode());
    }

    [Fact]
    public void InformationFrame_RoundTrip()
    {
        var frame = new HdlcFrame
        {
            Destination = B("00 02 C0 73"),
            Source = [0x23],
            Control = HdlcFrame.InformationControl(3, 5),
            Information = B("E6 E6 00 C0 01 C1 00 03 01 00 01 08 00 FF 02 00"),
            Segmented = true,
        };
        var bytes = frame.Encode();
        Assert.Equal(0x7E, bytes[0]);
        Assert.Equal(0x7E, bytes[^1]);
        Assert.Equal(0xA8, bytes[1] & 0xF8); // format 3 + segmentatsiya biti
        Assert.Equal(bytes.Length - 2, ((bytes[1] & 7) << 8) | bytes[2]);

        var decoded = HdlcFrame.Decode(bytes.AsSpan(1, bytes.Length - 2));
        Assert.Equal(HdlcFrameKind.Information, decoded.Kind);
        Assert.Equal(3, decoded.SendSequence);
        Assert.Equal(5, decoded.ReceiveSequence);
        Assert.True(decoded.PollFinal);
        Assert.True(decoded.Segmented);
        Assert.Equal(frame.Destination, decoded.Destination);
        Assert.Equal(frame.Source, decoded.Source);
        Assert.Equal(frame.Information, decoded.Information);
    }

    [Theory]
    [InlineData(0x93, HdlcFrameKind.Snrm)]
    [InlineData(0x53, HdlcFrameKind.Disc)]
    [InlineData(0x73, HdlcFrameKind.UnnumberedAck)]
    [InlineData(0x1F, HdlcFrameKind.DisconnectedMode)]
    [InlineData(0x97, HdlcFrameKind.FrameReject)]
    [InlineData(0x31, HdlcFrameKind.ReceiveReady)]
    [InlineData(0x10, HdlcFrameKind.Information)]
    public void KindOf(byte control, HdlcFrameKind kind) => Assert.Equal(kind, HdlcFrame.KindOf(control));

    [Fact]
    public void Decode_BadFcs_Throws()
    {
        var bytes = B("A0 07 03 21 93 0F 02");
        Assert.Throws<HdlcException>(() => HdlcFrame.Decode(bytes));
    }

    [Fact]
    public void Decode_BadHcs_Throws()
    {
        var bytes = new HdlcFrame { Destination = [0x21], Source = [0x03], Control = 0x10, Information = [1, 2, 3] }.Encode();
        var body = bytes[1..^1];
        body[5] ^= 0xFF; // HCS
        HdlcCrc.Write(body.AsSpan(0, body.Length - 2), body.AsSpan(body.Length - 2)); // FCS to'g'ri qoladi
        Assert.Throws<HdlcException>(() => HdlcFrame.Decode(body));
    }
}
