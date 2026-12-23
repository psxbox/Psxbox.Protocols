using System.Collections;
using Psxbox.Dlms.Data;
using static Psxbox.Dlms.Tests.Hex;

namespace Psxbox.Dlms.Tests;

public class AxdrTests
{
    private static DlmsData Read(string hex)
    {
        var r = new AxdrReader(B(hex));
        var d = r.ReadData();
        Assert.True(r.End, "barcha baytlar o'qilishi kerak");
        return d;
    }

    [Theory]
    [InlineData("06 00 00 30 39", DlmsDataType.UInt32, 12345d)]
    [InlineData("05 FF FF FF FE", DlmsDataType.Int32, -2d)]
    [InlineData("12 01 F4", DlmsDataType.UInt16, 500d)]
    [InlineData("10 FF 38", DlmsDataType.Int16, -200d)]
    [InlineData("0F FD", DlmsDataType.Int8, -3d)]
    [InlineData("11 FF", DlmsDataType.UInt8, 255d)]
    [InlineData("16 1E", DlmsDataType.Enum, 30d)]
    [InlineData("14 FF FF FF FF FF FF FF FF", DlmsDataType.Int64, -1d)]
    [InlineData("15 00 00 00 01 00 00 00 00", DlmsDataType.UInt64, 4294967296d)]
    [InlineData("17 40 49 0F DB", DlmsDataType.Float32, 3.1415927410125732d)]
    [InlineData("18 40 09 21 FB 54 44 2D 18", DlmsDataType.Float64, Math.PI)]
    [InlineData("03 01", DlmsDataType.Boolean, 1d)]
    public void Numbers(string hex, DlmsDataType type, double expected)
    {
        var d = Read(hex);
        Assert.Equal(type, d.Type);
        Assert.Equal(expected, d.ToDouble(), 6);
    }

    [Fact]
    public void ScalerUnitStructure()
    {
        var d = Read("02 02 0F FD 16 1E");
        Assert.Equal(DlmsDataType.Structure, d.Type);
        Assert.Equal((sbyte)-3, d.Items[0].Value);
        Assert.Equal((byte)30, d.Items[1].Value);
    }

    [Fact]
    public void Strings()
    {
        Assert.Equal(B("01 00 01 08 00 FF"), Read("09 06 01 00 01 08 00 FF").ToBytes());
        Assert.Equal("ABC", Read("0A 03 41 42 43").Value);
        Assert.Equal("Ўз", Read("0C 04 D0 8E D0 B7").Value);
    }

    [Fact]
    public void LongLengthForms()
    {
        var payload = new byte[200];
        payload[199] = 0xAA;
        var d = Read("09 81 C8" + Convert.ToHexString(payload));
        Assert.Equal(200, d.ToBytes().Length);

        var big = new byte[300];
        var d2 = Read("09 82 01 2C" + Convert.ToHexString(big));
        Assert.Equal(300, d2.ToBytes().Length);
    }

    [Fact]
    public void BitString_MsbFirst()
    {
        var d = Read("04 0A C0 40");
        var bits = (BitArray)d.Value!;
        Assert.Equal(10, bits.Length);
        Assert.Equal("1100000001", d.ToString());
    }

    [Fact]
    public void ArrayOfStructures()
    {
        var d = Read("01 02 02 02 12 00 01 06 00 00 00 0A 02 02 12 00 02 06 00 00 00 14");
        Assert.Equal(2, d.Items.Count);
        Assert.Equal(20u, d.Items[1].Items[1].Value);
    }

    [Fact]
    public void CompactArray()
    {
        // tavsif: structure{long-unsigned, double-long-unsigned}; mazmun: 2 qator
        var d = Read("13 02 02 12 06 0C 00 01 00 00 00 0A 00 02 00 00 00 14");
        Assert.Equal(DlmsDataType.Array, d.Type);
        Assert.Equal(2, d.Items.Count);
        Assert.Equal((ushort)2, d.Items[1].Items[0].Value);
        Assert.Equal(20u, d.Items[1].Items[1].Value);
    }

    [Fact]
    public void Truncated_Throws()
    {
        Assert.Throws<DlmsFormatException>(() => { var r = new AxdrReader(B("06 00 00")); r.ReadData(); });
        Assert.Throws<DlmsFormatException>(() => { var r = new AxdrReader(B("01 05 11 01")); r.ReadData(); });
        Assert.Throws<DlmsFormatException>(() => { var r = new AxdrReader(B("07 00")); r.ReadData(); });
    }

    [Fact]
    public void Writer_RoundTrip()
    {
        var value = DlmsData.Structure(
            DlmsData.UInt16(8), DlmsData.OctetString(B("00 00 01 00 00 FF")), DlmsData.Int8(2), DlmsData.UInt16(0),
            DlmsData.Array(DlmsData.UInt32(1), DlmsData.Int64(-5), DlmsData.Float64(1.5), DlmsData.VisibleString("x")),
            DlmsData.Boolean(true), DlmsData.Enum(3), DlmsData.Null,
            new DlmsData(DlmsDataType.BitString, new BitArray([true, false, true])));
        var bytes = new AxdrWriter().WriteData(value).ToArray();
        var r = new AxdrReader(bytes);
        Assert.Equal(value, r.ReadData());
        Assert.True(r.End);
    }

    [Fact]
    public void Writer_Length()
    {
        Assert.Equal(B("7F"), new AxdrWriter().WriteLength(127).ToArray());
        Assert.Equal(B("81 80"), new AxdrWriter().WriteLength(128).ToArray());
        Assert.Equal(B("82 01 00"), new AxdrWriter().WriteLength(256).ToArray());
    }
}

public class DlmsDateTimeTests
{
    [Fact]
    public void Parse_StandardDeviation()
    {
        // 2026-12-23 20:41:05, dev = -300 (UTC+5, Blue Book), status 0
        var dt = DlmsDateTime.FromBytes(B("07 EA 0C 17 03 14 29 05 00 FE D4 00"));
        Assert.Equal(2026, dt.Year);
        Assert.Equal(-300, dt.Deviation);
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 20, 41, 5, TimeSpan.FromHours(5)), dt.ToDateTimeOffset());
        Assert.Equal(new DateTimeOffset(2026, 12, 23, 20, 41, 5, TimeSpan.FromHours(-5)), dt.ToDateTimeOffset(DeviationMode.LocalMinusUtc));
    }

    [Fact]
    public void NotSpecifiedFields()
    {
        var dt = DlmsDateTime.FromBytes(B("FF FF FF FF FF 0A 00 FF FF 80 00 FF"));
        Assert.Null(dt.Year);
        Assert.Null(dt.Deviation);
        Assert.Equal(10, dt.Hour);
        Assert.Throws<InvalidOperationException>(() => dt.ToDateTimeOffset());
        Assert.Equal(B("FF FF FF FF FF 0A 00 FF FF 80 00 FF"), dt.ToBytes());
    }

    [Fact]
    public void FromDateTimeOffset_RoundTrip()
    {
        var value = new DateTimeOffset(2026, 1, 2, 3, 4, 5, 60, TimeSpan.FromHours(5));
        var dt = DlmsDateTime.FromDateTimeOffset(value);
        Assert.Equal(B("07 EA 01 02 FF 03 04 05 06 FE D4 00"), dt.ToBytes());
        Assert.Equal(value, dt.ToDateTimeOffset());

        var noDev = DlmsDateTime.FromDateTimeOffset(value, includeDeviation: false);
        Assert.Equal(B("07 EA 01 02 FF 03 04 05 06 80 00 FF"), noDev.ToBytes());
        Assert.Equal(new DateTimeOffset(2026, 1, 2, 3, 4, 5, 60, TimeSpan.FromHours(5)),
            noDev.ToDateTimeOffset(fallbackOffset: TimeSpan.FromHours(5)));
    }

    [Fact]
    public void ObisCode_Parse()
    {
        Assert.Equal(new ObisCode(1, 0, 1, 8, 0, 255), ObisCode.Parse("1.0.1.8.0.255"));
        Assert.Equal(new ObisCode(1, 0, 1, 8, 0, 255), ObisCode.Parse("1-0:1.8.0*255"));
        Assert.False(ObisCode.TryParse("1.0.1.8.0", out _));
        Assert.False(ObisCode.TryParse("1.0.1.8.0.256", out _));
        Assert.Equal("0.0.1.0.0.255", new ObisCode(0, 0, 1, 0, 0, 255).ToString());
    }
}
