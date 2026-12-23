using System.Security.Cryptography;

namespace Psxbox.Dlms.Apdu;

/// <summary>
/// Ishlab chiqaruvchiga xos HLS (mexanizm 2) funksiyasi: hisoblagich challenge'i va maxfiy kalitdan
/// javob hosil qiladi. <see cref="DlmsClientSettings.ManufacturerHlsFunction"/> orqali almashtiriladi.
/// </summary>
public delegate byte[] HlsFunction(ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> secret);

/// <summary>
/// HLS autentifikatsiya funksiyalari (Green Book, 4-pass: AARQ/AARE challenge almashuvi, keyin
/// Association LN reply_to_HLS_authentication).
/// </summary>
public static class Hls
{
    /// <summary>
    /// Mexanizm 2 uchun standart: challenge 16 baytga nol bilan to'ldiriladi va AES-128 ECB bilan
    /// 16 baytli kalitda shifrlanadi. Standart emas — ko'p hisoblagichlar shunday qiladi; hisoblagich
    /// boshqacha bo'lsa, o'z funksiyangizni bering.
    /// </summary>
    public static byte[] Aes128(ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> secret)
    {
        if (secret.Length != 16)
            throw new ArgumentException($"AES-128 kaliti 16 bayt bo'lishi kerak, {secret.Length} berildi.", nameof(secret));
        int length = (challenge.Length + 15) / 16 * 16;
        var block = new byte[Math.Max(16, length)];
        challenge.CopyTo(block);
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = secret.ToArray();
        return aes.EncryptEcb(block, PaddingMode.None);
    }

    /// <summary>Mexanizm 3: MD5(challenge ‖ secret).</summary>
    public static byte[] Md5(ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> secret)
        => MD5.HashData([.. challenge, .. secret]);

    /// <summary>Mexanizm 4: SHA-1(challenge ‖ secret).</summary>
    public static byte[] Sha1(ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> secret)
        => SHA1.HashData([.. challenge, .. secret]);

    /// <summary>
    /// Mexanizm 6: SHA-256(secret ‖ o'z system title ‖ boshqa tomon system title ‖ boshqa tomon challenge ‖ o'z challenge).
    /// Mijoz uchun: (stC, stS, StoC, CtoS); hisoblagich uchun: (stS, stC, CtoS, StoC).
    /// </summary>
    public static byte[] Sha256(ReadOnlySpan<byte> secret, ReadOnlySpan<byte> ownSystemTitle, ReadOnlySpan<byte> otherSystemTitle,
        ReadOnlySpan<byte> otherChallenge, ReadOnlySpan<byte> ownChallenge)
        => SHA256.HashData([.. secret, .. ownSystemTitle, .. otherSystemTitle, .. otherChallenge, .. ownChallenge]);

    internal static bool IsHls(DlmsAuthentication a) => a >= DlmsAuthentication.High;

    internal static void EnsureSupported(DlmsAuthentication a, bool ciphering = false)
    {
        if (a == DlmsAuthentication.HighGmac && !ciphering)
            throw new NotSupportedException("HighGmac uchun shifrlash sozlamalari (DlmsClientSettings.Security) kerak.");
        if (a == DlmsAuthentication.HighEcdsa || a > DlmsAuthentication.HighEcdsa)
            throw new NotSupportedException($"{a} autentifikatsiyasi qo'llanmaydi.");
    }

    /// <summary>Mijoz hisoblagichga yuboradigan f(StoC).</summary>
    internal static byte[] ClientResponse(DlmsAuthentication mechanism, ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> serverChallenge, ReadOnlySpan<byte> clientChallenge,
        ReadOnlySpan<byte> clientSystemTitle, ReadOnlySpan<byte> serverSystemTitle, HlsFunction? manufacturer)
        => mechanism switch
        {
            DlmsAuthentication.High => (manufacturer ?? Aes128)(serverChallenge, secret),
            DlmsAuthentication.HighMd5 => Md5(serverChallenge, secret),
            DlmsAuthentication.HighSha1 => Sha1(serverChallenge, secret),
            DlmsAuthentication.HighSha256 => Sha256(secret, clientSystemTitle, serverSystemTitle, serverChallenge, clientChallenge),
            _ => throw new NotSupportedException($"{mechanism} HLS emas yoki qo'llanmaydi."),
        };

    /// <summary>Hisoblagichdan kutiladigan f(CtoS).</summary>
    internal static byte[] ExpectedServerResponse(DlmsAuthentication mechanism, ReadOnlySpan<byte> secret,
        ReadOnlySpan<byte> serverChallenge, ReadOnlySpan<byte> clientChallenge,
        ReadOnlySpan<byte> clientSystemTitle, ReadOnlySpan<byte> serverSystemTitle, HlsFunction? manufacturer)
        => mechanism switch
        {
            DlmsAuthentication.High => (manufacturer ?? Aes128)(clientChallenge, secret),
            DlmsAuthentication.HighMd5 => Md5(clientChallenge, secret),
            DlmsAuthentication.HighSha1 => Sha1(clientChallenge, secret),
            DlmsAuthentication.HighSha256 => Sha256(secret, serverSystemTitle, clientSystemTitle, clientChallenge, serverChallenge),
            _ => throw new NotSupportedException($"{mechanism} HLS emas yoki qo'llanmaydi."),
        };
}
