namespace Psxbox.Modbus;

/// <summary>
/// Nostandart funksiya javobining uzunligini aniqlash qoidasi. RTU kadrida uzunlik maydoni yo'q,
/// shuning uchun javob qayerda tugashini chaqiruvchi aytishi kerak. TCP (MBAP) va ASCII (CR LF)
/// kadr chegarasini o'zi beradi — ularda bu qoida ishlatilmaydi.
/// </summary>
/// <remarks>"Ma'lumot" deganda funksiya kodidan keyingi, CRC'dan oldingi baytlar tushuniladi.</remarks>
public abstract record ModbusResponseLength
{
    private ModbusResponseLength() { }

    /// <summary>Ma'lumot uzunligi oldindan ma'lum.</summary>
    public static ModbusResponseLength Fixed(int dataLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(dataLength);
        return new FixedLength(dataLength);
    }

    /// <summary>
    /// Uzunlik javobning o'zida yozilgan (masalan, FC03 dagi kabi birinchi baytda).
    /// </summary>
    /// <param name="offset">Uzunlik maydoni ma'lumotning nechanchi baytidan boshlanadi</param>
    /// <param name="size">Uzunlik maydonining o'lchami: 1 yoki 2 bayt (big-endian)</param>
    /// <param name="extra">Uzunlik maydonidan keyin keladigan, lekin unda hisobga olinmagan baytlar soni</param>
    public static ModbusResponseLength Prefixed(int offset = 0, int size = 1, int extra = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        if (size is not (1 or 2))
            throw new ArgumentOutOfRangeException(nameof(size), size, "Uzunlik maydoni 1 yoki 2 bayt bo'lishi kerak");
        return new PrefixedLength(offset, size, extra);
    }

    /// <summary>
    /// Shu vaqt ichida yangi bayt kelmasa, javob tugagan deb hisoblanadi. Uzunlik umuman noma'lum
    /// bo'lgandagina ishlating: tarmoq (RTU over TCP, MQTT) kechikishidan katta qiymat tanlanmasa,
    /// kadr yarmida kesiladi va CRC xatosi chiqadi.
    /// </summary>
    public static ModbusResponseLength UntilSilence(TimeSpan silence)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(silence, TimeSpan.Zero);
        return new SilenceLength(silence);
    }

    internal sealed record FixedLength(int DataLength) : ModbusResponseLength;
    internal sealed record PrefixedLength(int Offset, int Size, int Extra) : ModbusResponseLength;
    internal sealed record SilenceLength(TimeSpan Silence) : ModbusResponseLength;
}
