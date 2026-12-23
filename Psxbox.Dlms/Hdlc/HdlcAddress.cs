namespace Psxbox.Dlms.Hdlc;

/// <summary>
/// HDLC server (hisoblagich) manzili: yuqori manzil — logical device, quyi manzil — physical device.
/// Kodlash 1, 2 yoki 4 bayt; har bayt 7 bit ma'lumot, eng kichik bit 1 — oxirgi bayt belgisi.
/// </summary>
public readonly record struct HdlcServerAddress(int Upper, int Lower, int Size)
{
    /// <summary>
    /// MyGateway sozlamalari (LogicalAddress, PhysicalAddress) bo'yicha manzil:
    /// logical = 0 bo'lsa bitta baytli manzil (qiymati <paramref name="physical"/>);
    /// aks holda ikkala qiymat ≤ 127 bo'lsa 2 bayt, kattaroq bo'lsa 4 bayt.
    /// </summary>
    public static HdlcServerAddress FromLogicalPhysical(int logical, int physical)
    {
        if (logical == 0) return new HdlcServerAddress(physical, 0, 1);
        if (logical <= 0x7F && physical <= 0x7F) return new HdlcServerAddress(logical, physical, 2);
        return new HdlcServerAddress(logical, physical, 4);
    }

    public byte[] Encode()
    {
        switch (Size)
        {
            case 1:
                Check(Upper, 0x7F, nameof(Upper));
                return [(byte)((Upper << 1) | 1)];
            case 2:
                Check(Upper, 0x7F, nameof(Upper));
                Check(Lower, 0x7F, nameof(Lower));
                return [(byte)(Upper << 1), (byte)((Lower << 1) | 1)];
            case 4:
                Check(Upper, 0x3FFF, nameof(Upper));
                Check(Lower, 0x3FFF, nameof(Lower));
                return
                [
                    (byte)((Upper >> 7) << 1), (byte)((Upper & 0x7F) << 1),
                    (byte)((Lower >> 7) << 1), (byte)(((Lower & 0x7F) << 1) | 1),
                ];
            default:
                throw new ArgumentOutOfRangeException(nameof(Size), Size, "Server manzili 1, 2 yoki 4 bayt bo'ladi.");
        }
    }

    /// <summary>Kadrdagi kodlangan manzildan (1/2/4 bayt).</summary>
    public static HdlcServerAddress Decode(ReadOnlySpan<byte> bytes)
    {
        static int V(byte b) => b >> 1;
        return bytes.Length switch
        {
            1 => new HdlcServerAddress(V(bytes[0]), 0, 1),
            2 => new HdlcServerAddress(V(bytes[0]), V(bytes[1]), 2),
            4 => new HdlcServerAddress((V(bytes[0]) << 7) | V(bytes[1]), (V(bytes[2]) << 7) | V(bytes[3]), 4),
            _ => throw new HdlcException($"Noto'g'ri server manzili uzunligi: {bytes.Length}"),
        };
    }

    private static void Check(int value, int max, string name)
    {
        if (value < 0 || value > max)
            throw new ArgumentOutOfRangeException(name, value, $"Manzil 0..{max} oralig'ida bo'lishi kerak.");
    }

    public override string ToString() => Size == 1 ? $"{Upper}" : $"{Upper}/{Lower}";
}

/// <summary>HDLC kanal qatlami xatosi (kadr, ketma-ketlik raqami, FRMR/DM javoblari).</summary>
public class HdlcException(string message) : DlmsException(message);
