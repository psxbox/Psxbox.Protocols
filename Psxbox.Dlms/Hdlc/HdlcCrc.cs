namespace Psxbox.Dlms.Hdlc;

/// <summary>
/// HDLC FCS/HCS (IEC 62056-46, ISO/IEC 13239): CRC-16/X-25 — polinom 0x1021 (teskari 0x8408),
/// boshlang'ich 0xFFFF, oxirida inversiya; kadrga kichik bayt birinchi yoziladi.
/// </summary>
public static class HdlcCrc
{
    private static readonly ushort[] Table = BuildTable();

    private static ushort[] BuildTable()
    {
        var table = new ushort[256];
        for (int i = 0; i < 256; i++)
        {
            ushort crc = (ushort)i;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 1) != 0 ? (ushort)((crc >> 1) ^ 0x8408) : (ushort)(crc >> 1);
            table[i] = crc;
        }
        return table;
    }

    public static ushort Compute(ReadOnlySpan<byte> data)
    {
        ushort crc = 0xFFFF;
        foreach (var b in data)
            crc = (ushort)((crc >> 8) ^ Table[(crc ^ b) & 0xFF]);
        return (ushort)~crc;
    }

    /// <summary>CRC ni <paramref name="destination"/> ga kichik bayt birinchi tartibda yozadi.</summary>
    public static void Write(ReadOnlySpan<byte> data, Span<byte> destination)
    {
        ushort crc = Compute(data);
        destination[0] = (byte)crc;
        destination[1] = (byte)(crc >> 8);
    }

    /// <summary><paramref name="data"/> oxiridagi 2 bayt undan oldingi qismning to'g'ri CRC'imi.</summary>
    public static bool Verify(ReadOnlySpan<byte> dataWithCrc)
    {
        if (dataWithCrc.Length < 2) return false;
        ushort crc = Compute(dataWithCrc[..^2]);
        return dataWithCrc[^2] == (byte)crc && dataWithCrc[^1] == (byte)(crc >> 8);
    }
}
