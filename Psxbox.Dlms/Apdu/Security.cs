using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Psxbox.Dlms.Apdu;

/// <summary>Xavfsizlik siyosati: APDU'lar qanday himoyalanadi (security control bayti bitlari).</summary>
[Flags]
public enum SecurityPolicy : byte
{
    None = 0,
    /// <summary>Autentifikatsiya (GMAC teg).</summary>
    Authenticated = 0x10,
    /// <summary>Shifrlash.</summary>
    Encrypted = 0x20,
    AuthenticatedEncrypted = Authenticated | Encrypted,
}

/// <summary>
/// xDLMS shifrlash sozlamalari (Green Book, security suite 0: AES-GCM-128). Kalitlar konfiguratsiyadan
/// beriladi — kodda yoki logda saqlamang.
/// </summary>
public sealed class DlmsSecuritySettings
{
    public SecurityPolicy Policy { get; set; } = SecurityPolicy.AuthenticatedEncrypted;

    /// <summary>Faqat 0 (AES-GCM-128) qo'llanadi.</summary>
    public byte SecuritySuite { get; set; }

    /// <summary>Global unicast encryption key (GUEK), 16 bayt.</summary>
    public byte[] BlockCipherKey { get; set; } = [];

    /// <summary>Global authentication key (GAK), 16 bayt.</summary>
    public byte[] AuthenticationKey { get; set; } = [];

    /// <summary>
    /// Keyingi yuboriladigan invocation counter. Har shifrlangan APDU dan keyin oshadi; ulanishdan oldin
    /// hisoblagichdan o'qilsa (<see cref="ReadInvocationCounter"/>), o'qilgan qiymat + 1 bo'ladi.
    /// </summary>
    public uint InvocationCounter { get; set; }

    /// <summary>Har ulanishdan oldin invocation counter'ni public client orqali o'qish.</summary>
    public bool ReadInvocationCounter { get; set; } = true;

    /// <summary>Invocation counter obyekti (Data, atribut 2).</summary>
    public ObisCode InvocationCounterObis { get; set; } = new(0, 0, 43, 1, 0, 255);

    /// <summary>Invocation counter'ni o'qish uchun public client manzili.</summary>
    public int PublicClientAddress { get; set; } = 16;

    internal void Validate(byte[]? clientSystemTitle)
    {
        if (SecuritySuite != 0) throw new NotSupportedException($"Security suite {SecuritySuite} qo'llanmaydi (faqat 0).");
        if (BlockCipherKey.Length != 16) throw new ArgumentException("BlockCipherKey 16 bayt bo'lishi kerak.");
        if (AuthenticationKey.Length != 16) throw new ArgumentException("AuthenticationKey 16 bayt bo'lishi kerak.");
        if (clientSystemTitle is not { Length: 8 }) throw new ArgumentException("Shifrlash uchun 8 baytli ClientSystemTitle kerak.");
        if (Policy == SecurityPolicy.None) throw new ArgumentException("Shifrlash yoqilgan, lekin Policy = None.");
    }
}

/// <summary>Shifrlangan APDU tekshiruvdan o'tmadi yoki noto'g'ri tuzilgan.</summary>
public class DlmsCipheringException(string message) : DlmsException(message);

/// <summary>
/// Global kalit bilan shifrlash (glo-ciphering), security suite 0:
/// APDU = teg | uzunlik | SC | IC(4) | ma'lumot [| T(12)]. IV = system title(8) ‖ IC(4),
/// AAD = SC ‖ AK (faqat autentifikatsiyada: SC ‖ AK ‖ ochiq APDU).
/// </summary>
public static class GloCipher
{
    public const int TagLength = 12;

    /// <summary>Ochiq xizmat tegi → glo- tegi (Green Book).</summary>
    public static byte ToGloTag(byte plainTag) => plainTag switch
    {
        0x01 => 0x21, // initiateRequest
        0x08 => 0x28, // initiateResponse
        0x0E => 0x2E, // confirmedServiceError
        0xC0 => 0xC8, // get-request
        0xC1 => 0xC9, // set-request
        0xC2 => 0xCA, // event-notification
        0xC3 => 0xCB, // action-request
        0xC4 => 0xCC, // get-response
        0xC5 => 0xCD, // set-response
        0xC7 => 0xCF, // action-response
        _ => throw new NotSupportedException($"0x{plainTag:X2} xizmati uchun glo-teg yo'q."),
    };

    public static bool IsGloTag(byte tag) => tag is 0x21 or 0x28 or 0x2E or (>= 0xC8 and <= 0xCF and not 0xCE);

    /// <summary>Ochiq APDU ni glo-APDU ga aylantiradi.</summary>
    public static byte[] Protect(ReadOnlySpan<byte> plainApdu, SecurityPolicy policy, uint invocationCounter,
        ReadOnlySpan<byte> systemTitle, ReadOnlySpan<byte> blockCipherKey, ReadOnlySpan<byte> authenticationKey)
    {
        byte tag = ToGloTag(plainApdu[0]);
        byte sc = (byte)policy; // suite 0, unicast kalit
        Span<byte> iv = stackalloc byte[12];
        BuildIv(systemTitle, invocationCounter, iv);

        byte[] payload;
        switch (policy)
        {
            case SecurityPolicy.AuthenticatedEncrypted:
            {
                payload = new byte[plainApdu.Length + TagLength];
                using var gcm = new AesGcm(blockCipherKey, TagLength);
                gcm.Encrypt(iv, plainApdu, payload.AsSpan(0, plainApdu.Length), payload.AsSpan(plainApdu.Length), [sc, .. authenticationKey]);
                break;
            }
            case SecurityPolicy.Authenticated:
            {
                payload = new byte[plainApdu.Length + TagLength];
                plainApdu.CopyTo(payload);
                using var gcm = new AesGcm(blockCipherKey, TagLength);
                gcm.Encrypt(iv, [], [], payload.AsSpan(plainApdu.Length), [sc, .. authenticationKey, .. plainApdu]);
                break;
            }
            case SecurityPolicy.Encrypted:
                payload = Ctr(blockCipherKey, iv, plainApdu);
                break;
            default:
                throw new ArgumentException($"Noto'g'ri xavfsizlik siyosati: {policy}");
        }

        int contentLength = 5 + payload.Length;
        var result = new List<byte>(contentLength + 4) { tag };
        if (contentLength < 0x80) result.Add((byte)contentLength);
        else if (contentLength <= 0xFF) result.AddRange([0x81, (byte)contentLength]);
        else result.AddRange([0x82, (byte)(contentLength >> 8), (byte)contentLength]);
        result.Add(sc);
        Span<byte> icBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(icBytes, invocationCounter);
        result.AddRange(icBytes);
        result.AddRange(payload);
        return result.ToArray();
    }

    /// <summary>
    /// glo-APDU ni ochadi. <paramref name="systemTitle"/> — jo'natuvchining (hisoblagichning) system title'i.
    /// Teg mos kelmasa <see cref="DlmsCipheringException"/>.
    /// </summary>
    public static (byte[] Apdu, SecurityPolicy Policy, uint InvocationCounter) Unprotect(ReadOnlySpan<byte> gloApdu,
        ReadOnlySpan<byte> systemTitle, ReadOnlySpan<byte> blockCipherKey, ReadOnlySpan<byte> authenticationKey)
    {
        if (gloApdu.Length < 7 || !IsGloTag(gloApdu[0]))
            throw new DlmsCipheringException("glo-ciphered APDU kutilgan edi.");
        int p = 1;
        int length = gloApdu[p++];
        if (length == 0x81) length = gloApdu[p++];
        else if (length == 0x82) { length = (gloApdu[p] << 8) | gloApdu[p + 1]; p += 2; }
        else if (length > 0x80) throw new DlmsCipheringException("glo-APDU: noto'g'ri uzunlik.");
        if (p + length > gloApdu.Length || length < 5) throw new DlmsCipheringException("glo-APDU qisqa.");

        var content = gloApdu.Slice(p, length);
        byte sc = content[0];
        if ((sc & 0x0F) != 0) throw new DlmsCipheringException($"Security suite {sc & 0x0F} qo'llanmaydi.");
        if ((sc & 0x80) != 0) throw new DlmsCipheringException("Broadcast kalit qo'llanmaydi.");
        if ((sc & 0x40) != 0) throw new DlmsCipheringException("Siqish (compression) qo'llanmaydi.");
        var policy = (SecurityPolicy)(sc & 0x30);
        uint ic = BinaryPrimitives.ReadUInt32BigEndian(content[1..5]);
        var data = content[5..];

        Span<byte> iv = stackalloc byte[12];
        BuildIv(systemTitle, ic, iv);
        byte[] apdu;
        try
        {
            switch (policy)
            {
                case SecurityPolicy.AuthenticatedEncrypted:
                {
                    if (data.Length < TagLength) throw new DlmsCipheringException("glo-APDU: teg yo'q.");
                    apdu = new byte[data.Length - TagLength];
                    using var gcm = new AesGcm(blockCipherKey, TagLength);
                    gcm.Decrypt(iv, data[..^TagLength], data[^TagLength..], apdu, [sc, .. authenticationKey]);
                    break;
                }
                case SecurityPolicy.Authenticated:
                {
                    if (data.Length < TagLength) throw new DlmsCipheringException("glo-APDU: teg yo'q.");
                    apdu = data[..^TagLength].ToArray();
                    using var gcm = new AesGcm(blockCipherKey, TagLength);
                    gcm.Decrypt(iv, [], data[^TagLength..], [], [sc, .. authenticationKey, .. apdu]);
                    break;
                }
                case SecurityPolicy.Encrypted:
                    apdu = Ctr(blockCipherKey, iv, data);
                    break;
                default:
                    throw new DlmsCipheringException("glo-APDU himoyalanmagan (SC = 0).");
            }
        }
        catch (AuthenticationTagMismatchException)
        {
            throw new DlmsCipheringException("glo-APDU autentifikatsiya tegi mos kelmadi: kalit yoki system title noto'g'ri.");
        }
        return (apdu, policy, ic);
    }

    /// <summary>
    /// HLS-GMAC (mexanizm 5) qiymati: SC(0x10) ‖ IC ‖ GMAC(SC ‖ AK ‖ challenge), IV = system title ‖ IC.
    /// </summary>
    public static byte[] HlsGmac(ReadOnlySpan<byte> challenge, uint invocationCounter, ReadOnlySpan<byte> systemTitle,
        ReadOnlySpan<byte> blockCipherKey, ReadOnlySpan<byte> authenticationKey)
    {
        const byte sc = (byte)SecurityPolicy.Authenticated;
        Span<byte> iv = stackalloc byte[12];
        BuildIv(systemTitle, invocationCounter, iv);
        var result = new byte[5 + TagLength];
        result[0] = sc;
        BinaryPrimitives.WriteUInt32BigEndian(result.AsSpan(1), invocationCounter);
        using var gcm = new AesGcm(blockCipherKey, TagLength);
        gcm.Encrypt(iv, [], [], result.AsSpan(5), [sc, .. authenticationKey, .. challenge]);
        return result;
    }

    private static void BuildIv(ReadOnlySpan<byte> systemTitle, uint ic, Span<byte> iv)
    {
        if (systemTitle.Length != 8) throw new DlmsCipheringException($"System title 8 bayt bo'lishi kerak, {systemTitle.Length} berildi.");
        systemTitle.CopyTo(iv);
        BinaryPrimitives.WriteUInt32BigEndian(iv[8..], ic);
    }

    /// <summary>GCM'ning shifrlash qismi (tegsiz): CTR, hisoblagich J0+1 = IV ‖ 00000002 dan.</summary>
    private static byte[] Ctr(ReadOnlySpan<byte> key, ReadOnlySpan<byte> iv, ReadOnlySpan<byte> input)
    {
        using var aes = System.Security.Cryptography.Aes.Create();
        aes.Key = key.ToArray();
        var output = new byte[input.Length];
        var counter = new byte[16];
        iv.CopyTo(counter);
        uint block = 2;
        for (int offset = 0; offset < input.Length; offset += 16, block++)
        {
            BinaryPrimitives.WriteUInt32BigEndian(counter.AsSpan(12), block);
            var keystream = aes.EncryptEcb(counter, PaddingMode.None);
            int n = Math.Min(16, input.Length - offset);
            for (int i = 0; i < n; i++) output[offset + i] = (byte)(input[offset + i] ^ keystream[i]);
        }
        return output;
    }
}
