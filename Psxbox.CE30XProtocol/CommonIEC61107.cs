using System.Buffers;
using System.Text;
using System.Text.RegularExpressions;
using Psxbox.Streams;
using Psxbox.Utils;

namespace Psxbox.CE30XProtocol
{
    public static partial class CommonIEC61107
    {
        public const byte SOH = 0x01;
        public const byte STX = 0x02;
        public const byte ETX = 0x03;
        public const byte ACK = 0x06;
        public const byte BBR = 0x28; // (
        public const byte EBR = 0x29; // )
        public const string VALUES_REGEX_PATTERN = @"\((.*?)\)";

        /// <summary>
        /// { 0x0D, 0x0A, 0X03 }
        /// </summary>
        /// <value></value>
        public static readonly byte[] DEFAULT_END = [0x0D, 0x0A, ETX];

        public static byte[] GetCommand(CE30XCommand command, string? function, params string[] paramsArg)
        {
            // OPTIMIZED: ArrayBufferWriter bilan 3 o'rniga 1 marta allocation
            var cmdStr = command.ToString();
            var paramStr = paramsArg.Length > 0 ? string.Join(",", paramsArg) : null;

            // O'lchamni taxminiy hisoblash: SOH + cmd + STX + func + BBR + params + EBR + ETX + checksum
            int estimatedSize = 6 + cmdStr.Length + (function?.Length ?? 0) + (paramStr?.Length ?? 0);

            var writer = new ArrayBufferWriter<byte>(estimatedSize);
            var span = writer.GetSpan(estimatedSize);
            int position = 0;

            // SOH
            span[position++] = SOH;

            // Command
            int cmdBytes = Encoding.ASCII.GetBytes(cmdStr, span[position..]);
            position += cmdBytes;

            // STX
            span[position++] = STX;

            // Function
            if (function != null)
            {
                int funcBytes = Encoding.ASCII.GetBytes(function, span[position..]);
                position += funcBytes;
            }

            // BBR
            span[position++] = BBR;

            // Parameters
            if (paramStr != null)
            {
                int paramBytes = Encoding.ASCII.GetBytes(paramStr, span[position..]);
                position += paramBytes;
            }

            // EBR + ETX
            span[position++] = EBR;
            span[position++] = ETX;

            writer.Advance(position);

            // Checksum hisoblash va qo'shish
            var written = writer.WrittenSpan;
            byte checksum = Calculators.Cacl7BitSum(written[1..]);

            span = writer.GetSpan(1);
            span[0] = checksum;
            writer.Advance(1);

            return writer.WrittenSpan.ToArray();

            // ESKI KOD (3 allocation):
            // List<byte> result = new();
            // result.Add(SOH);
            // result.AddRange(Encoding.ASCII.GetBytes(cmdStr));
            // result.Add(STX);
            // if (function != null)
            //     result.AddRange(Encoding.ASCII.GetBytes(function));
            // result.Add(BBR);
            // if (paramsArg.Length > 0)
            //     result.AddRange(Encoding.ASCII.GetBytes(string.Join(",", paramsArg)));
            // result.Add(EBR);
            // result.Add(ETX);
            // result.Add(Calculators.Cacl7BitSum(result.ToArray()[1..]));  // allocation #2
            // return result.ToArray();  // allocation #3
        }

        public static bool CheckSumIsTrue(byte[] msg)
        {
            return msg[^1] == Calculators.Cacl7BitSum(msg[1..^1]);
        }

        /// <summary>
        /// Ulanishda tashlab o'tiladigan eskirgan kadrlar soni chegarasi.
        /// Sekin hisoblagich timeout bo'lgan oldingi so'rovga ~20 s kechikib javob beradi va bu javob
        /// qayta ulanish paytida keladi. Har bir o'qishning o'z timeout'i bor, chegara esa
        /// kutishning cheksiz cho'zilishiga yo'l qo'ymaydi.
        /// </summary>
        public const int MaxStaleFrames = 4;

        /// <summary>
        /// Tashlab o'tiladigan qatorlar soni chegarasi. Bitta eskirgan kadr ko'p qatorli bo'lishi mumkin
        /// (masalan, tariflar bo'yicha energiya: "ET0PE(x)\r\n(t1)\r\n...(t5)\r\n"), shuning uchun
        /// kadrlar STX bo'yicha alohida sanaladi, bu chegara esa faqat favqulodda himoya.
        /// </summary>
        public const int MaxStaleLines = 256;

        public static async Task<bool> ConnectAndAuthorize(IStream stream, string id, string password = "")
        {
            var cmd = Encoding.ASCII.GetBytes($"/?{id}!\r\n");
            stream.Flush();
            await stream.WriteAsync(cmd);

            // Identifikatsiya qatori ("/XXX...\r\n") kelguncha eskirgan qatorlarni tashlab o'tamiz.
            byte[] responce = await stream.ReadUntilAsync("\r\n");
            for (int lines = 1, frames = 0; !IsIdentification(responce); lines++)
            {
                if (responce.Length == 0) throw new("Javob kelmadi");
                frames += responce.AsSpan().Count(STX);
                if (frames > MaxStaleFrames || lines > MaxStaleLines)
                    throw new($"Kelgan javob noto'g'ri: {Encoding.ASCII.GetString(responce)}");
                responce = await stream.ReadUntilAsync("\r\n");
            }

            cmd = Encoding.ASCII.GetBytes($"\u0006051\r\n");
            stream.Flush();
            await stream.WriteAsync(cmd);

            // P0 kadri kelguncha boshqa (eskirgan) kadrlarni tashlab o'tamiz.
            var p0 = $"{(char)SOH}P0{(char)STX}";
            string responceStr;
            for (int skipped = 0; ; skipped++)
            {
                responce = await stream.ReadUntilAsync(ETX);
                _ = await stream.ReadAsync(); // read last checksum byte
                responceStr = Encoding.ASCII.GetString(responce);
                if (responceStr.Contains(p0, StringComparison.Ordinal)) break;
                if (skipped >= MaxStaleFrames)
                    throw new($"Kelgan javob noto'g'ri: {responceStr}");
            }

            if (string.IsNullOrEmpty(password)) return true;

            cmd = GetCommand(CE30XCommand.P1, null, password);
            stream.Flush();
            await stream.WriteAsync(cmd);
            responce = await stream.ReadUntilAsync(0x06);
            if (responce.Length == 0) throw new("Kutilgan javob kelmadi!");

            return true;
        }

        /// <summary>
        /// Qatorda identifikatsiya belgisi '/' bormi. Kadr oxiridagi ETX'dan keyingi BCC bayti
        /// tasodifan '/' (0x2F) bo'lishi mumkin, shuning uchun ETX'dan keyin kelgan '/' hisoblanmaydi.
        /// </summary>
        private static bool IsIdentification(ReadOnlySpan<byte> line)
        {
            for (int i = 0; i < line.Length; i++)
            {
                if (line[i] == (byte)'/' && (i == 0 || line[i - 1] != ETX))
                    return true;
            }
            return false;
        }

        public static async Task Disconnect(IStream stream)
        {
            var cmd = Encoding.ASCII.GetBytes($"{(char)SOH}B0{(char)ETX}u");
            stream.Flush();
            await stream.WriteAsync(cmd);
            await Task.Delay(2000);
            stream.Flush();
        }

        public static IEnumerable<string> ParseResponseValues(string input)
        {
            MatchCollection result = ParseRegex().Matches(input);
            return result.Select(m => m.Groups[1].Value);
        }

        public static async Task<string> SendAndGet(IStream stream, CE30XCommand cmd, string func, byte[] waitingLastBytes, params string[] paramArg)
        {
            var sendData = GetCommand(cmd, func, paramArg);
            stream.Flush();
            await stream.WriteAsync(sendData);
            var result = await stream.ReadUntilAsync(waitingLastBytes);

            var checksum = await stream.ReadAsync();
            var startIndex = result.AsSpan().IndexOf(STX);
            if (startIndex == -1)
            {
                throw new Exception($"So'rov: {Encoding.ASCII.GetString(sendData)}, Kelgan javob noto'g'ri! Javob: {BitConverter.ToString(result)}");
            }
            var calcChecksum = Calculators.Cacl7BitSum(result[(startIndex + 1)..]);

            if (calcChecksum != checksum)
                throw new Exception($"So'rov: {Encoding.ASCII.GetString(sendData)}, Checksum noto'g'ri, kelgan: {checksum}, hisoblangan: {calcChecksum}");

            var resultStr = Encoding.ASCII.GetString(result);

            if (resultStr == "\u0002\u0003") return "";

            // Xato javoblari (masalan (ERR12)) func nomini o'z ichiga olmasligi mumkin
            // (faqat "(ERRxx)" ko'rinishida keladi), shuning uchun quyidagi
            // "!Contains(func)" tekshiruvidan oldin ajratiladi. Ilgari faqat ERR18 shu
            // tarzda ishlangan; boshqa ERRxx kodlar generic "Kelgan javob noto'g'ri"
            // xatosi bilan tashlanardi va chaqiruvchi kod ERR kodini ajrata olmasdi.
            var errMatch = ErrorRegex().Match(resultStr);

            if (errMatch.Success)
            {
                throw new IecQueryException($"So'rov: {Encoding.ASCII.GetString(sendData)}, Xato: {errMatch.Value}");
            }

            if (!resultStr.Contains(func, StringComparison.Ordinal))
                throw new Exception($"So'rov: {Encoding.ASCII.GetString(sendData)}, Kelgan javob noto'gri: {resultStr}");

            return resultStr;
        }

        /// <summary>
        /// W1 yozish komandasini yuboradi. Muvaffaqiyatda hisoblagich ACK (0x06) qaytaradi,
        /// xatoda (ERRxx) freymi keladi - bu holda Exception tashlanadi.
        /// </summary>
        public static async Task SendWrite(IStream stream, string func, params string[] paramArg)
        {
            var sendData = GetCommand(CE30XCommand.W1, func, paramArg);
            stream.Flush();
            await stream.WriteAsync(sendData);

            var first = await stream.ReadAsync();
            if (first == ACK) return;

            if (first is SOH or STX)
            {
                var frame = await stream.ReadUntilAsync(ETX);
                _ = await stream.ReadAsync(); // freymdan keyingi checksum bayti
                var text = Encoding.ASCII.GetString(frame);
                var errMatch = ErrorRegex().Match(text);
                var err = errMatch.Success ? errMatch.Value : text;
                throw new IecQueryException($"So'rov: {Encoding.ASCII.GetString(sendData)}, Xato: {err}");
            }

            throw new Exception($"So'rov: {Encoding.ASCII.GetString(sendData)}, Kutilmagan javob: 0x{first:X2}");
        }

        [GeneratedRegex(@"ERR\d+")]
        private static partial Regex ErrorRegex();
        [GeneratedRegex(VALUES_REGEX_PATTERN)]
        private static partial Regex ParseRegex();
    }

    [Serializable]
    public class IecQueryException : Exception
    {
        public IecQueryException()
        {
        }

        public IecQueryException(string? message) : base(message)
        {
        }

        public IecQueryException(string? message, Exception? innerException) : base(message, innerException)
        {
        }
    }
}
