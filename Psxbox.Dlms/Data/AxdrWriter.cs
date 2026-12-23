using System.Buffers.Binary;
using System.Collections;
using System.Text;

namespace Psxbox.Dlms.Data;

/// <summary>A-XDR kodlovchi (IEC 61334-6) — COSEM ma'lumotlari va xDLMS APDU maydonlari uchun.</summary>
public sealed class AxdrWriter
{
    private byte[] _buffer;
    private int _length;

    public AxdrWriter(int capacity = 64) => _buffer = new byte[capacity];

    public int Length => _length;
    public ReadOnlySpan<byte> WrittenSpan => _buffer.AsSpan(0, _length);
    public byte[] ToArray() => _buffer.AsSpan(0, _length).ToArray();

    private Span<byte> Grow(int count)
    {
        if (_length + count > _buffer.Length)
            System.Array.Resize(ref _buffer, Math.Max(_buffer.Length * 2, _length + count));
        var span = _buffer.AsSpan(_length, count);
        _length += count;
        return span;
    }

    public AxdrWriter WriteByte(byte value) { Grow(1)[0] = value; return this; }
    public AxdrWriter WriteBytes(ReadOnlySpan<byte> value) { value.CopyTo(Grow(value.Length)); return this; }
    public AxdrWriter WriteUInt16(ushort value) { BinaryPrimitives.WriteUInt16BigEndian(Grow(2), value); return this; }
    public AxdrWriter WriteUInt32(uint value) { BinaryPrimitives.WriteUInt32BigEndian(Grow(4), value); return this; }

    /// <summary>A-XDR uzunlik/son: &lt;0x80 bitta bayt, aks holda 0x8N va N bayt.</summary>
    public AxdrWriter WriteLength(int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length < 0x80) return WriteByte((byte)length);
        if (length <= 0xFF) return WriteByte(0x81).WriteByte((byte)length);
        if (length <= 0xFFFF) return WriteByte(0x82).WriteUInt16((ushort)length);
        return WriteByte(0x84).WriteUInt32((uint)length);
    }

    public AxdrWriter WriteObis(ObisCode code) { code.WriteTo(Grow(6)); return this; }

    /// <summary>Teg bilan to'liq COSEM <c>Data</c> qiymati.</summary>
    public AxdrWriter WriteData(DlmsData data)
    {
        WriteByte((byte)data.Type);
        switch (data.Type)
        {
            case DlmsDataType.Null:
            case DlmsDataType.DontCare:
                break;
            case DlmsDataType.Array:
            case DlmsDataType.Structure:
                var items = data.Items;
                WriteLength(items.Count);
                foreach (var item in items) WriteData(item);
                break;
            case DlmsDataType.Boolean:
                WriteByte((bool)data.Value! ? (byte)1 : (byte)0);
                break;
            case DlmsDataType.BitString:
                WriteBitString((BitArray)data.Value!);
                break;
            case DlmsDataType.Int32: BinaryPrimitives.WriteInt32BigEndian(Grow(4), Convert.ToInt32(data.Value)); break;
            case DlmsDataType.UInt32: WriteUInt32(Convert.ToUInt32(data.Value)); break;
            case DlmsDataType.Int8: WriteByte(unchecked((byte)Convert.ToSByte(data.Value))); break;
            case DlmsDataType.Int16: BinaryPrimitives.WriteInt16BigEndian(Grow(2), Convert.ToInt16(data.Value)); break;
            case DlmsDataType.UInt8:
            case DlmsDataType.Enum: WriteByte(Convert.ToByte(data.Value)); break;
            case DlmsDataType.UInt16: WriteUInt16(Convert.ToUInt16(data.Value)); break;
            case DlmsDataType.Int64: BinaryPrimitives.WriteInt64BigEndian(Grow(8), Convert.ToInt64(data.Value)); break;
            case DlmsDataType.UInt64: BinaryPrimitives.WriteUInt64BigEndian(Grow(8), Convert.ToUInt64(data.Value)); break;
            case DlmsDataType.Float32: BinaryPrimitives.WriteSingleBigEndian(Grow(4), Convert.ToSingle(data.Value)); break;
            case DlmsDataType.Float64: BinaryPrimitives.WriteDoubleBigEndian(Grow(8), Convert.ToDouble(data.Value)); break;
            case DlmsDataType.OctetString:
            case DlmsDataType.Bcd:
                var bytes = data.ToBytes();
                if (data.Type == DlmsDataType.OctetString) WriteLength(bytes.Length);
                WriteBytes(bytes);
                break;
            case DlmsDataType.VisibleString:
            case DlmsDataType.Utf8String:
                var text = data.Value as string ?? "";
                var encoded = data.Type == DlmsDataType.Utf8String ? Encoding.UTF8.GetBytes(text) : Encoding.ASCII.GetBytes(text);
                WriteLength(encoded.Length).WriteBytes(encoded);
                break;
            case DlmsDataType.DateTime:
            case DlmsDataType.Date:
            case DlmsDataType.Time:
                var raw = data.ToBytes();
                int expected = data.Type == DlmsDataType.DateTime ? 12 : data.Type == DlmsDataType.Date ? 5 : 4;
                if (raw.Length != expected)
                    throw new ArgumentException($"{data.Type} {expected} bayt bo'lishi kerak.");
                WriteBytes(raw);
                break;
            default:
                throw new NotSupportedException($"Kodlash qo'llanmaydi: {data.Type}");
        }
        return this;
    }

    private void WriteBitString(BitArray bits)
    {
        WriteLength(bits.Length);
        var span = Grow((bits.Length + 7) / 8);
        span.Clear();
        for (int i = 0; i < bits.Length; i++)
            if (bits[i]) span[i / 8] |= (byte)(0x80 >> (i % 8));
    }
}
