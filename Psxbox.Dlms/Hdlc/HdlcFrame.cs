namespace Psxbox.Dlms.Hdlc;

/// <summary>HDLC kadr turlari (boshqaruv maydoni bo'yicha).</summary>
public enum HdlcFrameKind
{
    Information,
    ReceiveReady,
    ReceiveNotReady,
    Snrm,
    Disc,
    UnnumberedAck,
    DisconnectedMode,
    FrameReject,
    UnnumberedInformation,
    Unknown,
}

/// <summary>
/// HDLC "frame format type 3" kadri (IEC 62056-46):
/// 7E | A0+S+uzunlik(2) | manzil_qabul | manzil_jo'natuvchi | boshqaruv | HCS | ma'lumot | FCS | 7E.
/// Uzunlik bayroqlarsiz barcha baytlarni sanaydi. Ma'lumot bo'lmasa HCS yo'q (faqat FCS).
/// </summary>
public sealed class HdlcFrame
{
    public const byte Flag = 0x7E;

    public required byte[] Destination { get; init; }
    public required byte[] Source { get; init; }
    public required byte Control { get; init; }
    public byte[] Information { get; init; } = [];
    /// <summary>Segmentatsiya biti: kadr davomi keyingi kadrda.</summary>
    public bool Segmented { get; init; }

    public HdlcFrameKind Kind => KindOf(Control);
    public bool PollFinal => (Control & 0x10) != 0;
    /// <summary>I-kadr jo'natish raqami N(S).</summary>
    public int SendSequence => (Control >> 1) & 0x07;
    /// <summary>I va S kadrlar uchun qabul raqami N(R).</summary>
    public int ReceiveSequence => (Control >> 5) & 0x07;

    // ---------------- boshqaruv maydonlari ----------------
    public static byte InformationControl(int sendSeq, int receiveSeq, bool poll = true)
        => (byte)(((receiveSeq & 7) << 5) | (poll ? 0x10 : 0) | ((sendSeq & 7) << 1));
    public static byte ReceiveReadyControl(int receiveSeq, bool poll = true)
        => (byte)(((receiveSeq & 7) << 5) | (poll ? 0x10 : 0) | 0x01);
    public const byte SnrmControl = 0x93;
    public const byte DiscControl = 0x53;
    public const byte UaControl = 0x73;
    public const byte DmControl = 0x1F;

    public static HdlcFrameKind KindOf(byte control)
    {
        if ((control & 0x01) == 0) return HdlcFrameKind.Information;
        if ((control & 0x03) == 0x01)
            return (control & 0x0F) switch
            {
                0x01 => HdlcFrameKind.ReceiveReady,
                0x05 => HdlcFrameKind.ReceiveNotReady,
                _ => HdlcFrameKind.Unknown,
            };
        return (control & 0xEF) switch
        {
            0x83 => HdlcFrameKind.Snrm,
            0x43 => HdlcFrameKind.Disc,
            0x63 => HdlcFrameKind.UnnumberedAck,
            0x0F => HdlcFrameKind.DisconnectedMode,
            0x87 => HdlcFrameKind.FrameReject,
            0x03 => HdlcFrameKind.UnnumberedInformation,
            _ => HdlcFrameKind.Unknown,
        };
    }

    /// <summary>Kadrni bayroqlari bilan baytlarga o'giradi.</summary>
    public byte[] Encode()
    {
        int headerLength = 2 + Destination.Length + Source.Length + 1; // format + manzillar + boshqaruv
        bool hasInfo = Information.Length > 0;
        int length = headerLength + (hasInfo ? 2 + Information.Length : 0) + 2;
        if (length > 0x7FF) throw new HdlcException($"Kadr juda uzun: {length} bayt (max 2047).");

        var frame = new byte[length + 2];
        frame[0] = Flag;
        frame[1] = (byte)(0xA0 | (Segmented ? 0x08 : 0) | ((length >> 8) & 0x07));
        frame[2] = (byte)length;
        int p = 3;
        Destination.CopyTo(frame, p); p += Destination.Length;
        Source.CopyTo(frame, p); p += Source.Length;
        frame[p++] = Control;
        if (hasInfo)
        {
            HdlcCrc.Write(frame.AsSpan(1, p - 1), frame.AsSpan(p)); p += 2;
            Information.CopyTo(frame, p); p += Information.Length;
        }
        HdlcCrc.Write(frame.AsSpan(1, p - 1), frame.AsSpan(p)); p += 2;
        frame[p] = Flag;
        return frame;
    }

    /// <summary>
    /// Bayroqlarsiz kadr tanasini (format baytidan FCS gacha) tahlil qiladi. CRC yoki tuzilish
    /// noto'g'ri bo'lsa <see cref="HdlcException"/>.
    /// </summary>
    public static HdlcFrame Decode(ReadOnlySpan<byte> body)
    {
        if (body.Length < 7) throw new HdlcException($"Kadr juda qisqa: {body.Length} bayt.");
        if ((body[0] & 0xF0) != 0xA0) throw new HdlcException($"Noma'lum kadr formati 0x{body[0]:X2}.");
        int length = ((body[0] & 0x07) << 8) | body[1];
        if (length != body.Length) throw new HdlcException($"Kadr uzunligi mos emas: sarlavhada {length}, kelgan {body.Length}.");
        if (!HdlcCrc.Verify(body)) throw new HdlcException("FCS xato.");

        int p = 2;
        int destEnd = AddressEnd(body, p);
        var dest = body[p..destEnd].ToArray();
        p = destEnd;
        int srcEnd = AddressEnd(body, p);
        var src = body[p..srcEnd].ToArray();
        p = srcEnd;
        if (p >= body.Length - 2) throw new HdlcException("Boshqaruv maydoni yo'q.");
        byte control = body[p++];

        byte[] info = [];
        int remaining = body.Length - 2 - p;
        if (remaining > 0)
        {
            if (remaining < 2 || !HdlcCrc.Verify(body[..(p + 2)])) throw new HdlcException("HCS xato.");
            p += 2;
            info = body[p..^2].ToArray();
        }

        return new HdlcFrame
        {
            Destination = dest,
            Source = src,
            Control = control,
            Information = info,
            Segmented = (body[0] & 0x08) != 0,
        };
    }

    private static int AddressEnd(ReadOnlySpan<byte> body, int start)
    {
        for (int i = start; i < body.Length - 2 && i < start + 4; i++)
            if ((body[i] & 0x01) != 0) return i + 1;
        throw new HdlcException("Manzil maydoni tugamadi.");
    }

    public override string ToString()
        => $"{Kind}{(Kind == HdlcFrameKind.Information ? $" N(S)={SendSequence} N(R)={ReceiveSequence}" : Kind is HdlcFrameKind.ReceiveReady or HdlcFrameKind.ReceiveNotReady ? $" N(R)={ReceiveSequence}" : "")}{(Segmented ? " S" : "")} info={Information.Length}";
}
