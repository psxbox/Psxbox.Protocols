using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Psxbox.Streams;

namespace Psxbox.Dlms.Hdlc;

/// <summary>
/// HDLC kanal qatlami (IEC 62056-46) <see cref="IStream"/> ustida: SNRM/UA, I-kadrlar ketma-ketlik
/// raqamlari, ikki tomonlama segmentatsiya (RR bilan), DISC. Oyna o'lchami 1.
/// Bir vaqtda bitta almashuv: chaqiruvlar ichki qulf bilan navbatga qo'yiladi.
/// </summary>
public sealed class HdlcTransport : IDlmsTransport
{
    private static readonly byte[] LlcRequest = [0xE6, 0xE6, 0x00];
    private static readonly byte[] LlcResponse = [0xE6, 0xE7, 0x00];

    private readonly IStream _stream;
    private readonly HdlcSettings _settings;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private readonly byte[] _clientAddress;
    private readonly byte[] _serverAddress;

    private int _sendSeq;     // keyingi yuboriladigan I-kadr N(S)
    private int _receiveSeq;  // kutilayotgan I-kadr N(S) = bizning N(R)
    private bool _flagPending; // oldingi kadrning yopuvchi bayrog'i keyingisining ochuvchisi bo'lishi mumkin

    public HdlcTransport(IStream stream, HdlcSettings settings, ILogger? logger = null)
    {
        _stream = stream ?? throw new ArgumentNullException(nameof(stream));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? NullLogger.Instance;
        if (settings.ClientAddress is < 0 or > 0x7F)
            throw new ArgumentOutOfRangeException(nameof(settings), "Mijoz manzili 0..127 bo'lishi kerak.");
        _clientAddress = [(byte)((settings.ClientAddress << 1) | 1)];
        _serverAddress = settings.ServerAddress.Encode();
        MaxInfoTransmit = settings.MaxInfoTransmit;
        MaxInfoReceive = settings.MaxInfoReceive;
    }

    public int RetryCount { get; set; } = 2;

    /// <summary>UA javobidan keyingi kelishilgan yuborish ma'lumot maydoni.</summary>
    public int MaxInfoTransmit { get; private set; }

    /// <summary>UA javobidan keyingi kelishilgan qabul ma'lumot maydoni.</summary>
    public int MaxInfoReceive { get; private set; }

    public bool IsOpen { get; private set; }

    // ====================== ULANISH ======================

    public async Task OpenAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!_stream.IsConnected)
                await _stream.ConnectAsync(cancellationToken).ConfigureAwait(false);
            _stream.Flush();
            _flagPending = false;

            var snrm = NewFrame(HdlcFrame.SnrmControl, ShouldSendSnrmParameters() ? EncodeParameters() : []);
            var ua = await ExchangeAsync(snrm, f => f.Kind is HdlcFrameKind.UnnumberedAck or HdlcFrameKind.DisconnectedMode
                                                    or HdlcFrameKind.FrameReject, cancellationToken).ConfigureAwait(false);
            if (ua.Kind != HdlcFrameKind.UnnumberedAck)
                throw new HdlcException($"Hisoblagich SNRM'ni rad etdi ({ua.Kind}).");

            ParseUaParameters(ua.Information);
            _sendSeq = 0;
            _receiveSeq = 0;
            IsOpen = true;
            _logger.LogDebug("HDLC ulandi: server {Server}, max info TX={Tx} RX={Rx}",
                _settings.ServerAddress, MaxInfoTransmit, MaxInfoReceive);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task CloseAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsOpen || !_stream.IsConnected) { IsOpen = false; return; }
            IsOpen = false;
            var disc = NewFrame(HdlcFrame.DiscControl, []);
            try
            {
                await ExchangeAsync(disc, f => f.Kind is HdlcFrameKind.UnnumberedAck or HdlcFrameKind.DisconnectedMode,
                    cancellationToken, retries: 0).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                _logger.LogDebug("DISC ga javob kelmadi.");
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool ShouldSendSnrmParameters()
        => _settings.SendSnrmParameters ?? (_settings.MaxInfoTransmit != 128 || _settings.MaxInfoReceive != 128 || _settings.WindowSize != 1);

    private byte[] EncodeParameters()
    {
        var p = new List<byte>();
        AddParameter(p, 0x05, (uint)_settings.MaxInfoTransmit);
        AddParameter(p, 0x06, (uint)_settings.MaxInfoReceive);
        AddParameter(p, 0x07, (uint)_settings.WindowSize, fixedLength: 4);
        AddParameter(p, 0x08, (uint)_settings.WindowSize, fixedLength: 4);
        return [0x81, 0x80, (byte)p.Count, .. p];
    }

    private static void AddParameter(List<byte> p, byte id, uint value, int fixedLength = 0)
    {
        int length = fixedLength > 0 ? fixedLength : value <= 0xFF ? 1 : value <= 0xFFFF ? 2 : 4;
        p.Add(id);
        p.Add((byte)length);
        for (int i = length - 1; i >= 0; i--) p.Add((byte)(value >> (8 * i)));
    }

    private void ParseUaParameters(byte[] info)
    {
        // 81 80 uzunlik { id uzunlik qiymat }...
        if (info.Length < 3 || info[0] != 0x81 || info[1] != 0x80) return;
        int end = Math.Min(info.Length, 3 + info[2]);
        for (int i = 3; i + 2 <= end;)
        {
            byte id = info[i];
            int len = info[i + 1];
            i += 2;
            if (i + len > end) break;
            uint value = 0;
            for (int k = 0; k < len; k++) value = (value << 8) | info[i + k];
            i += len;
            switch (id)
            {
                case 0x05: MaxInfoReceive = (int)value; break;  // server yuboradi = biz qabul qilamiz
                case 0x06: MaxInfoTransmit = (int)value; break; // server qabul qiladi = biz yuboramiz
            }
        }
    }

    // ====================== MA'LUMOT ALMASHUVI ======================

    public async Task<byte[]> SendReceiveAsync(byte[] apdu, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(apdu);
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!IsOpen) throw new HdlcException("HDLC ulanishi ochilmagan.");

            byte[] info = [.. LlcRequest, .. apdu];
            int chunk = Math.Max(1, MaxInfoTransmit);
            HdlcFrame response;
            int offset = 0;
            while (true)
            {
                int size = Math.Min(chunk, info.Length - offset);
                bool last = offset + size >= info.Length;
                var frame = new HdlcFrame
                {
                    Destination = _serverAddress,
                    Source = _clientAddress,
                    Control = HdlcFrame.InformationControl(_sendSeq, _receiveSeq),
                    Information = info[offset..(offset + size)],
                    Segmented = !last,
                };
                int expectedAck = (_sendSeq + 1) & 7;
                response = await ExchangeAsync(frame, f => f.Kind is HdlcFrameKind.Information or HdlcFrameKind.ReceiveReady
                                                             or HdlcFrameKind.ReceiveNotReady or HdlcFrameKind.FrameReject
                                                             or HdlcFrameKind.DisconnectedMode
                                                        && IsNotDuplicate(f), cancellationToken).ConfigureAwait(false);
                ThrowIfRejected(response);
                if (response.ReceiveSequence != expectedAck && response.Kind != HdlcFrameKind.Information)
                    throw new HdlcException($"Hisoblagich kadrni tasdiqlamadi: N(R)={response.ReceiveSequence}, kutilgan {expectedAck}.");
                _sendSeq = expectedAck;
                offset += size;
                if (last) break;
                if (response.Kind == HdlcFrameKind.Information)
                    throw new HdlcException("Segmentlangan so'rov tugamasdan hisoblagich javob berdi.");
            }

            return await ReceiveResponseAsync(response, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool IsNotDuplicate(HdlcFrame f)
    {
        if (f.Kind != HdlcFrameKind.Information || f.SendSequence == _receiveSeq) return true;
        _logger.LogDebug("Takroriy I-kadr e'tiborsiz qoldirildi: N(S)={Ns}, kutilgan {Expected}", f.SendSequence, _receiveSeq);
        return false;
    }

    private async Task<byte[]> ReceiveResponseAsync(HdlcFrame frame, CancellationToken ct)
    {
        var buffer = new List<byte>(256);
        bool first = true;
        while (true)
        {
            // Oxirgi so'rov segmentiga RR kelgan bo'lsa (ba'zi hisoblagichlar), javobni so'raymiz
            if (frame.Kind != HdlcFrameKind.Information)
            {
                frame = await ExchangeAsync(NewFrame(HdlcFrame.ReceiveReadyControl(_receiveSeq), []),
                    f => (f.Kind is HdlcFrameKind.Information && IsNotDuplicate(f)) || f.Kind is HdlcFrameKind.FrameReject
                         or HdlcFrameKind.DisconnectedMode, ct).ConfigureAwait(false);
                ThrowIfRejected(frame);
                continue;
            }

            _receiveSeq = (_receiveSeq + 1) & 7;
            var data = frame.Information.AsSpan();
            if (first)
            {
                if (data.StartsWith(LlcResponse)) data = data[LlcResponse.Length..];
                else if (data.StartsWith(LlcRequest)) data = data[LlcRequest.Length..]; // ba'zi hisoblagichlar
                first = false;
            }
            buffer.AddRange(data);

            if (!frame.Segmented) return [.. buffer];

            frame = await ExchangeAsync(NewFrame(HdlcFrame.ReceiveReadyControl(_receiveSeq), []),
                f => (f.Kind is HdlcFrameKind.Information && IsNotDuplicate(f)) || f.Kind is HdlcFrameKind.FrameReject
                     or HdlcFrameKind.DisconnectedMode, ct).ConfigureAwait(false);
            ThrowIfRejected(frame);
        }
    }

    private static void ThrowIfRejected(HdlcFrame frame)
    {
        if (frame.Kind == HdlcFrameKind.FrameReject)
            throw new HdlcException("Hisoblagich kadrni rad etdi (FRMR).");
        if (frame.Kind == HdlcFrameKind.DisconnectedMode)
            throw new HdlcException("Hisoblagich ulanmagan holatda (DM).");
    }

    private HdlcFrame NewFrame(byte control, byte[] info) => new()
    {
        Destination = _serverAddress,
        Source = _clientAddress,
        Control = control,
        Information = info,
    };

    /// <summary>
    /// Kadrni yuboradi va <paramref name="accept"/> qabul qilgan javob kadrini qaytaradi. Javob
    /// kelmasa (timeout) shu kadrni <see cref="RetryCount"/> marta qayta yuboradi.
    /// </summary>
    private async Task<HdlcFrame> ExchangeAsync(HdlcFrame request, Func<HdlcFrame, bool> accept,
        CancellationToken ct, int? retries = null)
    {
        var bytes = request.Encode();
        int attempts = (retries ?? RetryCount) + 1;
        for (int attempt = 1; ; attempt++)
        {
            _logger.LogTrace("TX {Frame}: {Hex}", request, Convert.ToHexString(bytes));
            await _stream.WriteAsync(bytes).WaitAsync(ct).ConfigureAwait(false);
            if (_settings.SendDelayMs > 0)
                await Task.Delay(_settings.SendDelayMs, ct).ConfigureAwait(false);
            try
            {
                while (true)
                {
                    var frame = await ReadFrameAsync(ct).ConfigureAwait(false);
                    if (accept(frame)) return frame;
                    _logger.LogDebug("Kutilmagan kadr o'tkazib yuborildi: {Frame}", frame);
                }
            }
            catch (TimeoutException) when (attempt < attempts)
            {
                _logger.LogDebug("Javob kelmadi, qayta yuborilmoqda ({Attempt}/{Total})", attempt, attempts - 1);
            }
        }
    }

    // ====================== KADR O'QISH ======================

    /// <summary>
    /// Bizga yo'naltirilgan, CRC'si to'g'ri keyingi kadrni o'qiydi. Buzuq baytlar va boshqa mijozga
    /// yo'naltirilgan kadrlar tashlab yuboriladi. Butun kadr uchun <see cref="HdlcSettings.ResponseTimeoutMs"/>.
    /// </summary>
    internal async Task<HdlcFrame> ReadFrameAsync(CancellationToken ct)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(_settings.ResponseTimeoutMs);
        try
        {
            while (true)
            {
                var frame = await TryReadFrameAsync(cts.Token).ConfigureAwait(false);
                if (frame is null) continue;
                if (!frame.Destination.AsSpan().SequenceEqual(_clientAddress))
                {
                    _logger.LogDebug("Boshqa manzilga kadr o'tkazib yuborildi: {Frame}", frame);
                    continue;
                }
                return frame;
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            throw new TimeoutException($"Hisoblagich {_settings.ResponseTimeoutMs} ms ichida javob bermadi.");
        }
    }

    private async Task<HdlcFrame?> TryReadFrameAsync(CancellationToken ct)
    {
        byte b;
        if (!_flagPending)
        {
            do { b = await _stream.ReadAsync(ct).ConfigureAwait(false); } while (b != HdlcFrame.Flag);
        }
        _flagPending = false;

        // Yonma-yon bayroqlar (oldingi kadr oxiri + yangisi boshi)
        do { b = await _stream.ReadAsync(ct).ConfigureAwait(false); } while (b == HdlcFrame.Flag);

        if ((b & 0xF0) != 0xA0)
        {
            _logger.LogDebug("Kadr formati kutilmagan bayt 0x{Byte:X2}, qayta sinxronlash", b);
            return null;
        }
        byte second = await _stream.ReadAsync(ct).ConfigureAwait(false);
        int length = ((b & 0x07) << 8) | second;
        if (length < 7) return null;

        var body = new byte[length];
        body[0] = b;
        body[1] = second;
        int read = 2;
        while (read < length)
        {
            var chunk = new byte[length - read];
            int n = await _stream.ReadAsync(chunk, ct).ConfigureAwait(false);
            if (n <= 0) throw new TimeoutException("Kadr to'liq kelmadi.");
            chunk.AsSpan(0, n).CopyTo(body.AsSpan(read));
            read += n;
        }
        byte closing = await _stream.ReadAsync(ct).ConfigureAwait(false);
        _logger.LogTrace("RX: 7E{Hex}{Closing:X2}", Convert.ToHexString(body), closing);
        if (closing == HdlcFrame.Flag) _flagPending = true;
        else
        {
            _logger.LogDebug("Kadr bayroq bilan tugamadi (0x{Byte:X2})", closing);
            return null;
        }

        try
        {
            return HdlcFrame.Decode(body);
        }
        catch (HdlcException ex)
        {
            _logger.LogDebug("Buzuq kadr tashlab yuborildi: {Error}", ex.Message);
            return null;
        }
    }
}
