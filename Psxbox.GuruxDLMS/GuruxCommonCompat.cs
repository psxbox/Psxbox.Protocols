#nullable enable
using System.Text;

namespace Psxbox.GuruxDLMS;

/// <summary>
/// Gurux.Common 9 da olib tashlangan <c>GXCommon.GetAsByteArray</c>, <c>ByteArrayToObject</c> va
/// <c>EqualBytes</c> o'rnini bosuvchi lokal yordamchilar. Xulq Gurux.Common 8.4.2503.602 ni
/// reflection orqali chaqirib olingan natijalarga moslangan (testlar: GuruxCommonCompatTests).
/// </summary>
public static class GuruxCommonCompat
{
    /// <summary>
    /// Qiymatni baytlarga o'giradi (EOP terminatori uchun). 8.4 bilan bir xil: byte[] — o'zi,
    /// string — UTF-8, char — bitta bayt, sonlar — little-endian, bool — 4 bayt.
    /// </summary>
    public static byte[] GetAsByteArray(object value) => value switch
    {
        null => throw new ArgumentNullException(nameof(value)),
        byte[] bytes => bytes,
        byte b => [b],
        sbyte sb => [unchecked((byte)sb)],
        char c => [unchecked((byte)c)],
        string s => Encoding.UTF8.GetBytes(s),
        short v => BitConverter.GetBytes(v),
        ushort v => BitConverter.GetBytes(v),
        int v => BitConverter.GetBytes(v),
        uint v => BitConverter.GetBytes(v),
        long v => BitConverter.GetBytes(v),
        ulong v => BitConverter.GetBytes(v),
        float v => BitConverter.GetBytes(v),
        double v => BitConverter.GetBytes(v),
        bool v => BitConverter.GetBytes(v ? 1 : 0),
        _ => throw new ArgumentException($"Unsupported EOP type: {value.GetType()}", nameof(value)),
    };

    /// <summary>
    /// Qabul qilingan baytlarni <paramref name="type"/> ga o'giradi: byte[] — nusxa, string — UTF-8.
    /// Reader'lar faqat shu ikki turni ishlatadi.
    /// </summary>
    public static object ByteArrayToObject(byte[] data, Type type, out int readBytes)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (type == typeof(byte[]))
        {
            readBytes = data.Length;
            return data.ToArray();
        }
        if (type == typeof(string))
        {
            readBytes = 0; // 8.4 ham string uchun 0 qaytarardi
            return Encoding.UTF8.GetString(data);
        }
        throw new NotSupportedException($"Unsupported reply type: {type}");
    }

    /// <summary>
    /// Ikki bayt massivi tengmi. Eslatma: 8.4 dagi GXCommon.EqualBytes ba'zan noto'g'ri edi
    /// (masalan 01-02 va 01-03 ni teng deb qaytarardi); bu yerda to'liq taqqoslanadi.
    /// </summary>
    public static bool EqualBytes(byte[]? a, byte[]? b)
        => a is null ? b is null : b is not null && a.AsSpan().SequenceEqual(b);
}
