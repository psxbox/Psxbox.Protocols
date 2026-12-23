using System.Globalization;

namespace Psxbox.Dlms;

/// <summary>
/// OBIS kodi (COSEM logical name) — 6 bayt: A.B.C.D.E.F (IEC 62056-6-1).
/// Matn ko'rinishi: "1.0.1.8.0.255" yoki "1-0:1.8.0*255".
/// </summary>
public readonly struct ObisCode : IEquatable<ObisCode>
{
    private readonly ulong _value;

    public ObisCode(byte a, byte b, byte c, byte d, byte e, byte f)
    {
        _value = ((ulong)a << 40) | ((ulong)b << 32) | ((ulong)c << 24) | ((ulong)d << 16) | ((ulong)e << 8) | f;
    }

    public byte A => (byte)(_value >> 40);
    public byte B => (byte)(_value >> 32);
    public byte C => (byte)(_value >> 24);
    public byte D => (byte)(_value >> 16);
    public byte E => (byte)(_value >> 8);
    public byte F => (byte)_value;

    public static ObisCode FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length != 6)
            throw new ArgumentException($"OBIS kodi 6 bayt bo'lishi kerak, {bytes.Length} berildi.", nameof(bytes));
        return new ObisCode(bytes[0], bytes[1], bytes[2], bytes[3], bytes[4], bytes[5]);
    }

    public byte[] ToBytes() => [A, B, C, D, E, F];

    public void WriteTo(Span<byte> destination)
    {
        destination[0] = A; destination[1] = B; destination[2] = C;
        destination[3] = D; destination[4] = E; destination[5] = F;
    }

    /// <summary>"1.0.1.8.0.255", "1-0:1.8.0*255", "1-0:1.8.0.255" ko'rinishlarini qabul qiladi.</summary>
    public static ObisCode Parse(string text)
    {
        if (TryParse(text, out var code)) return code;
        throw new FormatException($"Noto'g'ri OBIS kodi: '{text}'");
    }

    public static bool TryParse(string? text, out ObisCode code)
    {
        code = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split(['.', '-', ':', '*', ' '], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length != 6) return false;
        Span<byte> b = stackalloc byte[6];
        for (int i = 0; i < 6; i++)
        {
            if (!byte.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out b[i])) return false;
        }
        code = FromBytes(b);
        return true;
    }

    public static implicit operator ObisCode(string text) => Parse(text);

    public override string ToString() => $"{A}.{B}.{C}.{D}.{E}.{F}";
    public bool Equals(ObisCode other) => _value == other._value;
    public override bool Equals(object? obj) => obj is ObisCode o && Equals(o);
    public override int GetHashCode() => _value.GetHashCode();
    public static bool operator ==(ObisCode left, ObisCode right) => left.Equals(right);
    public static bool operator !=(ObisCode left, ObisCode right) => !left.Equals(right);
}
