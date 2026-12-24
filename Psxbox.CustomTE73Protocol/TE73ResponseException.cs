namespace Psxbox.CustomTE73Protocol;

/// <summary>
/// Hisoblagich to'g'ri freym bilan javob berdi, lekin so'ralgan qiymatni bermadi (masalan, register yo'q).
/// Aloqa ishlayapti, so'rovni takrorlash natijani o'zgartirmaydi.
/// </summary>
/// <param name="message">Xabar</param>
/// <param name="errorCode">DL/T 645-2007 xato so'zi (ERR), hisoblagich uni qaytargan bo'lsa</param>
public class TE73ResponseException(string message, byte? errorCode = null) : Exception(message)
{
    public byte? ErrorCode { get; } = errorCode;
}
