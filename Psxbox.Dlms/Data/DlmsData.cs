using System.Collections;
using System.Globalization;
using System.Text;

namespace Psxbox.Dlms.Data;

/// <summary>
/// Bitta COSEM qiymati: tur tegi va .NET qiymati.
/// <list type="bullet">
/// <item>Array/Structure — <see cref="Items"/> (<see cref="IReadOnlyList{T}"/>)</item>
/// <item>OctetString/DateTime/Date/Time/Bcd — <c>byte[]</c></item>
/// <item>BitString — <see cref="BitArray"/> (bit 0 = birinchi baytning eng katta biti)</item>
/// <item>Butun sonlar — o'z turida (sbyte, short, int, long, byte, ushort, uint, ulong)</item>
/// </list>
/// </summary>
public sealed class DlmsData : IEquatable<DlmsData>
{
    public static readonly DlmsData Null = new(DlmsDataType.Null, null);

    public DlmsDataType Type { get; }
    public object? Value { get; }

    public DlmsData(DlmsDataType type, object? value)
    {
        Type = type;
        Value = value;
    }

    public IReadOnlyList<DlmsData> Items => Value as IReadOnlyList<DlmsData>
        ?? throw new InvalidOperationException($"{Type} turida elementlar yo'q.");

    public bool IsNull => Type == DlmsDataType.Null;
    public bool IsNumeric => Type is DlmsDataType.Int8 or DlmsDataType.Int16 or DlmsDataType.Int32 or DlmsDataType.Int64
        or DlmsDataType.UInt8 or DlmsDataType.UInt16 or DlmsDataType.UInt32 or DlmsDataType.UInt64
        or DlmsDataType.Enum or DlmsDataType.Float32 or DlmsDataType.Float64;

    // ---------- Fabrikalar ----------
    public static DlmsData Array(params IEnumerable<DlmsData> items) => new(DlmsDataType.Array, items.ToArray());
    public static DlmsData Structure(params IEnumerable<DlmsData> items) => new(DlmsDataType.Structure, items.ToArray());
    public static DlmsData Boolean(bool v) => new(DlmsDataType.Boolean, v);
    public static DlmsData Int8(sbyte v) => new(DlmsDataType.Int8, v);
    public static DlmsData Int16(short v) => new(DlmsDataType.Int16, v);
    public static DlmsData Int32(int v) => new(DlmsDataType.Int32, v);
    public static DlmsData Int64(long v) => new(DlmsDataType.Int64, v);
    public static DlmsData UInt8(byte v) => new(DlmsDataType.UInt8, v);
    public static DlmsData UInt16(ushort v) => new(DlmsDataType.UInt16, v);
    public static DlmsData UInt32(uint v) => new(DlmsDataType.UInt32, v);
    public static DlmsData UInt64(ulong v) => new(DlmsDataType.UInt64, v);
    public static DlmsData Enum(byte v) => new(DlmsDataType.Enum, v);
    public static DlmsData Float32(float v) => new(DlmsDataType.Float32, v);
    public static DlmsData Float64(double v) => new(DlmsDataType.Float64, v);
    public static DlmsData OctetString(byte[] v) => new(DlmsDataType.OctetString, v);
    public static DlmsData VisibleString(string v) => new(DlmsDataType.VisibleString, v);
    public static DlmsData DateTime(DlmsDateTime v) => new(DlmsDataType.DateTime, v.ToBytes());

    // ---------- O'giruvchilar ----------

    /// <summary>Raqamli qiymat (Int*, UInt*, Enum, Float*, Boolean) double sifatida.</summary>
    public double ToDouble() => Value switch
    {
        sbyte v => v,
        short v => v,
        int v => v,
        long v => v,
        byte v => v,
        ushort v => v,
        uint v => v,
        ulong v => v,
        float v => v,
        double v => v,
        bool v => v ? 1 : 0,
        _ => throw new InvalidCastException($"{Type} raqamga o'girilmaydi."),
    };

    public long ToInt64() => Value switch
    {
        sbyte v => v,
        short v => v,
        int v => v,
        long v => v,
        byte v => v,
        ushort v => v,
        uint v => v,
        ulong v => checked((long)v),
        bool v => v ? 1 : 0,
        _ => throw new InvalidCastException($"{Type} butun songa o'girilmaydi."),
    };

    public byte[] ToBytes() => Value as byte[] ?? throw new InvalidCastException($"{Type} baytlar emas.");

    /// <summary>OctetString(12) yoki DateTime qiymatini COSEM sana-vaqtiga o'giradi.</summary>
    public DlmsDateTime ToDateTime() => DlmsDateTime.FromBytes(ToBytes());

    public ObisCode ToObisCode() => ObisCode.FromBytes(ToBytes());

    public override string ToString() => Value switch
    {
        null => "null",
        byte[] b when Type == DlmsDataType.DateTime || (Type == DlmsDataType.OctetString && b.Length == 12 && DlmsDateTime.LooksLikeDateTime(b))
            => DlmsDateTime.FromBytes(b).ToString(),
        byte[] b => Convert.ToHexString(b),
        IReadOnlyList<DlmsData> items => $"{(Type == DlmsDataType.Array ? "[" : "{")}{string.Join(", ", items)}{(Type == DlmsDataType.Array ? "]" : "}")}",
        BitArray bits => BitsToString(bits),
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => Value.ToString() ?? "",
    };

    private static string BitsToString(BitArray bits)
    {
        var sb = new StringBuilder(bits.Length);
        for (int i = 0; i < bits.Length; i++) sb.Append(bits[i] ? '1' : '0');
        return sb.ToString();
    }

    public bool Equals(DlmsData? other)
    {
        if (other is null || other.Type != Type) return false;
        return (Value, other.Value) switch
        {
            (null, null) => true,
            (byte[] a, byte[] b) => a.AsSpan().SequenceEqual(b),
            (IReadOnlyList<DlmsData> a, IReadOnlyList<DlmsData> b) => a.Count == b.Count && a.Zip(b).All(p => p.First.Equals(p.Second)),
            (BitArray a, BitArray b) => a.Length == b.Length && BitsToString(a) == BitsToString(b),
            var (a, b) => Equals(a, b),
        };
    }

    public override bool Equals(object? obj) => obj is DlmsData d && Equals(d);
    public override int GetHashCode() => HashCode.Combine(Type, Value is byte[] or IReadOnlyList<DlmsData> or BitArray ? 0 : Value?.GetHashCode() ?? 0);
}
