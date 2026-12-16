namespace Psxbox.Mercury;

/// <summary>
/// Hisoblagich ma'lumot o'rniga 4 baytli holat javobini qaytardi (xato kodi bilan).
/// </summary>
public sealed class MercuryResponseException(byte statusCode)
    : Exception($"Hisoblagich xato javobi: 0x{statusCode:X2} - {Describe(statusCode)}")
{
    public byte StatusCode { get; } = statusCode;

    public static string Describe(byte statusCode) => statusCode switch
    {
        0x00 => "OK",
        0x01 => "Noto'g'ri buyruq yoki parametr",
        0x02 => "Hisoblagich ichki xatosi",
        0x03 => "Kirish darajasi yetarli emas",
        0x04 => "Ichki soat bugun allaqachon tuzatilgan",
        0x05 => "Aloqa kanali ochilmagan",
        _ => "Noma'lum holat kodi"
    };
}
