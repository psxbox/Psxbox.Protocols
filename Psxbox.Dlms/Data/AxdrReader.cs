using System.Buffers.Binary;
using System.Collections;
using System.Text;

namespace Psxbox.Dlms.Data;

/// <summary>A-XDR dekodlovchi. Yetarli bayt bo'lmasa <see cref="DlmsFormatException"/>.</summary>
public ref struct AxdrReader
{
    private readonly ReadOnlySpan<byte> _data;
    private int _position;

    public AxdrReader(ReadOnlySpan<byte> data)
    {
        _data = data;
        _position = 0;
    }

    public readonly int Position => _position;
    public readonly int Remaining => _data.Length - _position;
    public readonly bool End => _position >= _data.Length;

    private ReadOnlySpan<byte> Take(int count)
    {
        if (count < 0 || _position + count > _data.Length)
            throw new DlmsFormatException($"Kutilmagan oxir: {_position}-o'rinda {count} bayt kerak, {Remaining} qoldi.");
        var span = _data.Slice(_position, count);
        _position += count;
        return span;
    }

    public byte ReadByte() => Take(1)[0];
    public readonly byte PeekByte() => End ? throw new DlmsFormatException("Kutilmagan oxir.") : _data[_position];
    public ReadOnlySpan<byte> ReadBytes(int count) => Take(count);
    public ReadOnlySpan<byte> ReadRest() => Take(Remaining);
    public ushort ReadUInt16() => BinaryPrimitives.ReadUInt16BigEndian(Take(2));
    public uint ReadUInt32() => BinaryPrimitives.ReadUInt32BigEndian(Take(4));

    public int ReadLength()
    {
        byte first = ReadByte();
        if (first < 0x80) return first;
        int n = first & 0x7F;
        if (n is 0 or > 4) throw new DlmsFormatException($"Noto'g'ri uzunlik prefiksi 0x{first:X2}.");
        uint value = 0;
        foreach (var b in Take(n)) value = (value << 8) | b;
        if (value > int.MaxValue) throw new DlmsFormatException("Uzunlik juda katta.");
        return (int)value;
    }

    /// <summary>Teg bilan to'liq COSEM <c>Data</c>.</summary>
    public DlmsData ReadData()
    {
        var type = (DlmsDataType)ReadByte();
        if (type == DlmsDataType.CompactArray) return ReadCompactArray();
        return ReadValue(type);
    }

    private DlmsData ReadValue(DlmsDataType type)
    {
        switch (type)
        {
            case DlmsDataType.Null: return DlmsData.Null;
            case DlmsDataType.DontCare: return new DlmsData(DlmsDataType.DontCare, null);
            case DlmsDataType.Array:
            case DlmsDataType.Structure:
            {
                int count = ReadLength();
                if (count > Remaining) throw new DlmsFormatException($"Elementlar soni ({count}) qolgan baytlardan ko'p.");
                var items = new DlmsData[count];
                for (int i = 0; i < count; i++) items[i] = ReadData();
                return new DlmsData(type, items);
            }
            default:
                return ReadScalar(type);
        }
    }

    /// <summary>Tegsiz skalyar qiymat (compact-array ichida ham ishlatiladi).</summary>
    private DlmsData ReadScalar(DlmsDataType type) => type switch
    {
        DlmsDataType.Boolean => new(type, ReadByte() != 0),
        DlmsDataType.BitString => new(type, ReadBitString()),
        DlmsDataType.Int32 => new(type, BinaryPrimitives.ReadInt32BigEndian(Take(4))),
        DlmsDataType.UInt32 => new(type, ReadUInt32()),
        DlmsDataType.OctetString => new(type, Take(ReadLength()).ToArray()),
        DlmsDataType.VisibleString => new(type, Encoding.ASCII.GetString(Take(ReadLength()))),
        DlmsDataType.Utf8String => new(type, Encoding.UTF8.GetString(Take(ReadLength()))),
        DlmsDataType.Bcd => new(type, Take(1).ToArray()),
        DlmsDataType.Int8 => new(type, unchecked((sbyte)ReadByte())),
        DlmsDataType.Int16 => new(type, BinaryPrimitives.ReadInt16BigEndian(Take(2))),
        DlmsDataType.UInt8 => new(type, ReadByte()),
        DlmsDataType.UInt16 => new(type, ReadUInt16()),
        DlmsDataType.Int64 => new(type, BinaryPrimitives.ReadInt64BigEndian(Take(8))),
        DlmsDataType.UInt64 => new(type, BinaryPrimitives.ReadUInt64BigEndian(Take(8))),
        DlmsDataType.Enum => new(type, ReadByte()),
        DlmsDataType.Float32 => new(type, BinaryPrimitives.ReadSingleBigEndian(Take(4))),
        DlmsDataType.Float64 => new(type, BinaryPrimitives.ReadDoubleBigEndian(Take(8))),
        DlmsDataType.DateTime => new(type, Take(12).ToArray()),
        DlmsDataType.Date => new(type, Take(5).ToArray()),
        DlmsDataType.Time => new(type, Take(4).ToArray()),
        _ => throw new DlmsFormatException($"Noma'lum ma'lumot turi tegi 0x{(byte)type:X2}."),
    };

    private BitArray ReadBitString()
    {
        int bitCount = ReadLength();
        var bytes = Take((bitCount + 7) / 8);
        var bits = new BitArray(bitCount);
        for (int i = 0; i < bitCount; i++) bits[i] = (bytes[i / 8] & (0x80 >> (i % 8))) != 0;
        return bits;
    }

    // ---------------- compact-array (Blue Book) ----------------

    private sealed record TypeDescription(DlmsDataType Type, int Count, TypeDescription[] Children);

    private TypeDescription ReadTypeDescription()
    {
        var type = (DlmsDataType)ReadByte();
        switch (type)
        {
            case DlmsDataType.Array:
                int n = ReadUInt16();
                return new(type, n, [ReadTypeDescription()]);
            case DlmsDataType.Structure:
                int count = ReadLength();
                var children = new TypeDescription[count];
                for (int i = 0; i < count; i++) children[i] = ReadTypeDescription();
                return new(type, count, children);
            default:
                return new(type, 0, []);
        }
    }

    private DlmsData ReadCompactArray()
    {
        var description = ReadTypeDescription();
        int contentLength = ReadLength();
        int end = _position + contentLength;
        if (end > _data.Length) throw new DlmsFormatException("compact-array mazmuni qisqa.");
        var items = new List<DlmsData>();
        while (_position < end) items.Add(ReadDescribed(description));
        if (_position != end) throw new DlmsFormatException("compact-array mazmuni tavsifga mos emas.");
        return new DlmsData(DlmsDataType.Array, items.ToArray());
    }

    private DlmsData ReadDescribed(TypeDescription d)
    {
        switch (d.Type)
        {
            case DlmsDataType.Structure:
                var s = new DlmsData[d.Children.Length];
                for (int i = 0; i < s.Length; i++) s[i] = ReadDescribed(d.Children[i]);
                return new DlmsData(DlmsDataType.Structure, s);
            case DlmsDataType.Array:
                var a = new DlmsData[d.Count];
                for (int i = 0; i < a.Length; i++) a[i] = ReadDescribed(d.Children[0]);
                return new DlmsData(DlmsDataType.Array, a);
            case DlmsDataType.Null:
                return DlmsData.Null;
            default:
                return ReadScalar(d.Type);
        }
    }
}
