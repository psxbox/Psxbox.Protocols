using Psxbox.Streams;
using Psxbox.Utils;

namespace Psxbox.CustomTE73Protocol;

/// <summary>
/// TE73 hisoblagichlaridan DL/T 645-2007 protokoli bo'yicha o'qish (0x11 — ma'lumot o'qish).
/// </summary>
public class ReaderTE73(IStream stream)
{
    private const byte FrameStart = 0x68;
    private const byte FrameEnd = 0x16;
    private const byte Preamble = 0xFE;
    private const byte PreambleLength = 4;
    private const byte DataOffset = 0x33;
    private const byte AddressWildcard = 0xAA;
    private const int AddressLength = 6;
    private const int RegisterLength = 4;

    private const byte ReadCommand = 0x11;
    private const byte ReadResponse = 0x91;
    private const byte ReadResponseWithMore = 0xB1;
    private const byte ReadError = 0xD1;

    private readonly IStream stream = stream;

    /// <summary>
    /// Registerdan qiymatni o'qib olish
    /// </summary>
    /// <param name="id">Meter ID — 12 tagacha raqam; qisqasi chapdan nol bilan to'ldiriladi</param>
    /// <param name="register">Register (DI3 DI2 DI1 DI0) — 8 ta hex belgi, masalan 00010000</param>
    /// <param name="ignoreLastBit">Eng yuqori (ishora) bitni tashlab yuborish — natija doim musbat</param>
    /// <param name="signed">Eng yuqori bit ishora: 1 bo'lsa natija "-" bilan qaytadi.
    /// <paramref name="ignoreLastBit"/> dan ustun</param>
    /// <returns>Kasr nuqtasiz qiymat string sifatida</returns>
    /// <exception cref="ArgumentException">ID yoki register formati noto'g'ri</exception>
    /// <exception cref="Exception">Javob noto'g'ri yoki hisoblagich xato qaytardi</exception>
    public async Task<string> ReadDataAsync(string id, string register, bool ignoreLastBit = false,
        bool signed = false)
    {
        var meterId = EncodeAddress(id);
        var encodedRegister = EncodeRegister(register);

        stream.Flush();
        await stream.WriteAsync(GetRequestPackage(encodedRegister, meterId)).ConfigureAwait(false);

        var (command, data) = await ReadResponseAsync(meterId).ConfigureAwait(false);

        switch (command)
        {
            case ReadResponse:
                break;
            case ReadError:
                var error = data.Length > 0 ? (byte)(data[0] - DataOffset) : (byte)0;
                throw new Exception($"Hisoblagich xato qaytardi (register {register}): " +
                    $"{DescribeError(error)} (ERR={error:X2})");
            case ReadResponseWithMore:
                throw new Exception($"Register {register} javobi bir nechta freymdan iborat — qo'llab-quvvatlanmaydi");
            default:
                throw new Exception($"Javob funksiya codi: {command:X2}");
        }

        if (data.Length < RegisterLength || !data.AsSpan(0, RegisterLength).SequenceEqual(encodedRegister))
        {
            throw new Exception("Savol registeri javob registeri bilan bir xil emas");
        }

        if (data.Length == RegisterLength)
        {
            throw new Exception($"Register {register} uchun javobda ma'lumot yo'q");
        }

        return DecodeValue(data[RegisterLength..], ignoreLastBit, signed);
    }

    /// <summary>Bitta javob freymini o'qiydi; ID, CS va yakuniy baytni tekshiradi.</summary>
    private async Task<(byte Command, byte[] Data)> ReadResponseAsync(byte[] meterId)
    {
        // Boshidagi 0xFE baytlari shu yerda o'tkazib yuboriladi
        await stream.ReadUntilAsync(FrameStart).ConfigureAwait(false);
        List<byte> response = [FrameStart];

        byte[] respMeterId = new byte[AddressLength];
        await stream.ReadAsync(respMeterId).ConfigureAwait(false);
        if (!AddressMatches(meterId, respMeterId))
        {
            throw new Exception("Meter ID bir xil emas");
        }
        response.AddRange(respMeterId);

        byte separator = await stream.ReadAsync().ConfigureAwait(false);
        if (separator != FrameStart)
        {
            throw new Exception($"ID dan keyin 0x68 kutilgan, {separator:X2} keldi");
        }
        response.Add(separator);

        byte command = await stream.ReadAsync().ConfigureAwait(false);
        response.Add(command);

        byte dataCount = await stream.ReadAsync().ConfigureAwait(false);
        response.Add(dataCount);

        byte[] data = new byte[dataCount];
        await stream.ReadAsync(data).ConfigureAwait(false);
        response.AddRange(data);

        byte crc = await stream.ReadAsync().ConfigureAwait(false);
        byte calculatedCrc = Calculators.Modulo256(response);
        if (crc != calculatedCrc)
        {
            throw new Exception($"Kelgan CRC {crc:X2} hisoblangan CRC {calculatedCrc:X2}" +
                $" bilan bir xil emas!");
        }

        byte endByte = await stream.ReadAsync().ConfigureAwait(false);
        if (endByte != FrameEnd)
        {
            throw new Exception($"Javob oxiri bayti 0x16 emas, balki {endByte:X2}");
        }

        return (command, data);
    }

    private static byte[] GetRequestPackage(byte[] encodedRegister, byte[] meterId)
    {
        List<byte> frame =
        [
            FrameStart, .. meterId, FrameStart,
            ReadCommand, RegisterLength, .. encodedRegister
        ];
        frame.Add(Calculators.Modulo256(frame));
        frame.Add(FrameEnd);

        // Uyg'otish baytlari CS ga kirmaydi
        return [.. Enumerable.Repeat(Preamble, PreambleLength), .. frame];
    }

    /// <summary>ID ni 6 baytli BCD manzilga aylantiradi (kichik bayt oldin). "AA" juftligi — niqob.</summary>
    private static byte[] EncodeAddress(string id)
    {
        const int digits = AddressLength * 2;
        var padded = id.Trim().PadLeft(digits, '0');

        if (padded.Length != digits || string.IsNullOrWhiteSpace(id))
            throw new ArgumentException($"Hisoblagich ID si 1 dan {digits} tagacha raqam bo'lishi kerak: '{id}'", nameof(id));

        var address = new byte[AddressLength];
        for (int i = 0; i < AddressLength; i++)
        {
            var pair = padded.AsSpan(i * 2, 2);
            bool isWildcard = pair.Equals("AA", StringComparison.OrdinalIgnoreCase);
            if (!isWildcard && !(char.IsAsciiDigit(pair[0]) && char.IsAsciiDigit(pair[1])))
                throw new ArgumentException($"Hisoblagich ID sida noto'g'ri belgi bor: '{id}'", nameof(id));

            address[AddressLength - 1 - i] = Convert.FromHexString(pair)[0];
        }
        return address;
    }

    private static byte[] EncodeRegister(string register)
    {
        var trimmed = register.Trim();
        if (trimmed.Length != RegisterLength * 2 || !trimmed.All(char.IsAsciiHexDigit))
            throw new ArgumentException($"Register {RegisterLength * 2} ta hex belgi bo'lishi kerak: '{register}'", nameof(register));

        return EncodeValue(trimmed);
    }

    private static bool AddressMatches(byte[] requested, byte[] received)
        => requested.Zip(received).All(x => x.First == AddressWildcard || x.First == x.Second);

    /// <summary>DL/T 645-2007, C ilova: xato so'zi ERR bitlari.</summary>
    private static string DescribeError(byte error)
    {
        (byte Mask, string Text)[] descriptions =
        [
            (0x01, "boshqa xato"),
            (0x02, "so'ralgan ma'lumot yo'q"),
            (0x04, "parol xato yoki ruxsat yo'q"),
            (0x08, "aloqa tezligini o'zgartirib bo'lmaydi"),
            (0x10, "yillik zonalar soni oshib ketgan"),
            (0x20, "kunlik davrlar soni oshib ketgan"),
            (0x40, "tariflar soni oshib ketgan"),
        ];

        var active = descriptions.Where(x => (error & x.Mask) != 0).Select(x => x.Text).ToArray();
        return active.Length > 0 ? string.Join(", ", active) : "noma'lum xato";
    }

    /// <summary>Freymdagi ma'lumot baytlarini (kichik bayt oldin, +0x33) raqamlar qatoriga aylantiradi.</summary>
    public static string DecodeValue(byte[] bytes, bool ignoreLastBit = false, bool signed = false)
    {
        // Explicit Enumerable.Reverse to avoid binding to Array.Reverse (void)
        var decoded = Enumerable.Reverse(bytes).Select(x => (byte)(x - DataOffset)).ToArray();

        bool negative = false;
        if ((ignoreLastBit || signed) && decoded.Length > 0)
        {
            negative = signed && (decoded[0] & 0x80) != 0;
            decoded[0] &= 0x7F;
        }

        var value = Convert.ToHexString(decoded);
        return negative ? "-" + value : value;
    }

    /// <summary>Hex/BCD qatorni freym baytlariga aylantiradi (kichik bayt oldin, +0x33).</summary>
    public static byte[] EncodeValue(string value)
    {
        if (value.Length % 2 != 0)
            throw new ArgumentException("Qiymat uzunligi 2 ga bo'linishi kerak");

        return Enumerable.Reverse(Convert.FromHexString(value))
            .Select(x => (byte)(x + DataOffset))
            .ToArray();
    }
}
