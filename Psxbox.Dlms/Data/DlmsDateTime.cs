using System.Buffers.Binary;
using System.Globalization;

namespace Psxbox.Dlms.Data;

/// <summary>Sana-vaqt <c>deviation</c> maydonining ishorasi.</summary>
public enum DeviationMode
{
    /// <summary>Blue Book bo'yicha: deviation = UTC − mahalliy vaqt (UTC+5 → −300).</summary>
    UtcMinusLocal,
    /// <summary>Ba'zi hisoblagichlar teskari yozadi: deviation = mahalliy − UTC (UTC+5 → +300).</summary>
    LocalMinusUtc,
}

/// <summary>
/// COSEM date-time (12 bayt, Blue Book): yil(2) oy kun hafta_kuni soat daqiqa soniya
/// sekund_yuzdan_biri deviation(2, ishorali, daqiqa) clock_status. "Ko'rsatilmagan" maydonlar null.
/// </summary>
public readonly record struct DlmsDateTime(
    int? Year, int? Month, int? Day, int? DayOfWeek,
    int? Hour, int? Minute, int? Second, int? Hundredths,
    int? Deviation, byte? ClockStatus)
{
    public const int Length = 12;
    private const short DeviationNotSpecified = unchecked((short)0x8000);

    public static DlmsDateTime FromBytes(ReadOnlySpan<byte> b)
    {
        if (b.Length != Length)
            throw new ArgumentException($"date-time 12 bayt bo'lishi kerak, {b.Length} berildi.");
        ushort year = BinaryPrimitives.ReadUInt16BigEndian(b);
        short dev = BinaryPrimitives.ReadInt16BigEndian(b[9..]);
        return new DlmsDateTime(
            year == 0xFFFF ? null : year,
            Spec(b[2]), Spec(b[3]), Spec(b[4]), Spec(b[5]), Spec(b[6]), Spec(b[7]), Spec(b[8]),
            dev == DeviationNotSpecified ? null : dev,
            b[11] == 0xFF ? null : b[11]);
    }

    private static int? Spec(byte v) => v == 0xFF ? null : v;

    public byte[] ToBytes()
    {
        var b = new byte[Length];
        BinaryPrimitives.WriteUInt16BigEndian(b, (ushort)(Year ?? 0xFFFF));
        b[2] = (byte)(Month ?? 0xFF);
        b[3] = (byte)(Day ?? 0xFF);
        b[4] = (byte)(DayOfWeek ?? 0xFF);
        b[5] = (byte)(Hour ?? 0xFF);
        b[6] = (byte)(Minute ?? 0xFF);
        b[7] = (byte)(Second ?? 0xFF);
        b[8] = (byte)(Hundredths ?? 0xFF);
        BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(9), (short)(Deviation ?? DeviationNotSpecified));
        b[11] = ClockStatus ?? 0xFF;
        return b;
    }

    /// <summary>
    /// <see cref="DateTimeOffset"/> dan. <paramref name="includeDeviation"/> false bo'lsa deviation
    /// "ko'rsatilmagan" (0x8000) yoziladi — vaqt hisoblagichning mahalliy vaqti sifatida tushuniladi.
    /// </summary>
    public static DlmsDateTime FromDateTimeOffset(DateTimeOffset value, bool includeDeviation = true,
        DeviationMode mode = DeviationMode.UtcMinusLocal, bool includeDayOfWeek = false)
    {
        int offsetMinutes = (int)value.Offset.TotalMinutes;
        int? deviation = includeDeviation ? (mode == DeviationMode.UtcMinusLocal ? -offsetMinutes : offsetMinutes) : null;
        int? dow = includeDayOfWeek ? (value.DayOfWeek == System.DayOfWeek.Sunday ? 7 : (int)value.DayOfWeek) : null;
        return new DlmsDateTime(value.Year, value.Month, value.Day, dow,
            value.Hour, value.Minute, value.Second, value.Millisecond / 10,
            deviation, includeDeviation ? 0 : null);
    }

    /// <summary>
    /// <see cref="DateTimeOffset"/> ga. Deviation ko'rsatilmagan bo'lsa <paramref name="fallbackOffset"/>
    /// (berilmasa UTC) ishlatiladi. Yil/oy/kun/soat/daqiqa ko'rsatilmagan bo'lsa xato.
    /// </summary>
    public DateTimeOffset ToDateTimeOffset(DeviationMode mode = DeviationMode.UtcMinusLocal, TimeSpan? fallbackOffset = null)
    {
        if (Year is null || Month is null || Day is null || Hour is null || Minute is null
            || Month > 12 || Day > 31)
            throw new InvalidOperationException($"To'liq bo'lmagan sana-vaqt: {this}");

        TimeSpan offset = Deviation is int d
            ? TimeSpan.FromMinutes(mode == DeviationMode.UtcMinusLocal ? -d : d)
            : fallbackOffset ?? TimeSpan.Zero;
        int ms = Hundredths is int h && h < 100 ? h * 10 : 0;
        return new DateTimeOffset(Year.Value, Month.Value, Day.Value, Hour.Value, Minute.Value,
            Second is int s && s < 60 ? s : 0, ms, offset);
    }

    /// <summary>12 baytlik octet-string sana-vaqtga o'xshaydimi (ToString uchun taxmin).</summary>
    internal static bool LooksLikeDateTime(ReadOnlySpan<byte> b)
    {
        if (b.Length != Length) return false;
        bool month = b[2] is >= 1 and <= 12 or >= 0xFD;
        bool day = b[3] is >= 1 and <= 31 or >= 0xFD;
        bool hour = b[5] < 24 || b[5] == 0xFF;
        bool minute = b[6] < 60 || b[6] == 0xFF;
        return month && day && hour && minute;
    }

    public override string ToString()
    {
        static string P(int? v, int w) => v?.ToString("D" + w, CultureInfo.InvariantCulture) ?? new string('*', w);
        var s = $"{P(Year, 4)}-{P(Month, 2)}-{P(Day, 2)} {P(Hour, 2)}:{P(Minute, 2)}:{P(Second, 2)}";
        if (Deviation is int d) s += $" dev={d}";
        return s;
    }
}
