using System.Threading.Channels;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;
using Psxbox.Streams;

namespace Psxbox.Dlms.Tests;

/// <summary>
/// Test uchun HDLC + xDLMS hisoblagich simulyatori, <see cref="IStream"/> sifatida. Mijoz yozgan
/// kadrlarni tahlil qiladi va javob baytlarini o'qish navbatiga qo'yadi.
/// </summary>
internal sealed class FakeMeter : IStream
{
    private readonly Channel<byte> _rx = Channel.CreateUnbounded<byte>();
    private readonly byte[] _clientAddress;
    private readonly byte[] _serverAddress;

    private int _ns, _nr;
    private readonly List<byte> _incomingSegments = [];
    private readonly Queue<byte[]> _pendingSegments = new();
    private byte[]? _blockSource;
    private int _blockOffset;
    private uint _blockNumber;
    private byte _blockInvokeId;

    public FakeMeter(int clientAddress = 16, HdlcServerAddress? server = null)
    {
        _clientAddress = [(byte)((clientAddress << 1) | 1)];
        _serverAddress = (server ?? new HdlcServerAddress(1, 0, 1)).Encode();
    }

    // ---------------- sozlamalar ----------------
    public Dictionary<CosemAttribute, DlmsData> Objects { get; } = [];
    public Dictionary<CosemAttribute, DataAccessResult> Errors { get; } = [];
    public Func<CosemAttribute, SelectiveAccess, DlmsData>? SelectiveHandler { get; set; }
    public Func<CosemMethod, DlmsData?, ActionResult>? ActionHandler { get; set; }
    public byte[]? Password { get; set; }
    public Conformance Conformance { get; set; } = Conformance.DefaultLn;
    /// <summary>Hisoblagich yuboradigan maksimal ma'lumot maydoni (HDLC segmentatsiya).</summary>
    public int MaxInfoTransmit { get; set; } = 128;
    public int MaxInfoReceive { get; set; } = 128;
    /// <summary>GET javobi shu baytdan katta bo'lsa blokli uzatish.</summary>
    public int BlockSize { get; set; } = 1000;
    /// <summary>Shuncha keyingi kadrga javob bermaslik (qayta yuborishni tekshirish uchun).</summary>
    public int DropNextFrames { get; set; }
    /// <summary>Har javob oldidan qo'shiladigan baytlar (shovqin).</summary>
    public byte[] Noise { get; set; } = [];

    // ---------------- kuzatuv ----------------
    public List<HdlcFrame> ReceivedFrames { get; } = [];
    public List<byte[]> ReceivedApdus { get; } = [];
    public bool Associated { get; private set; }
    public bool HdlcConnected { get; private set; }

    // ---------------- IStream ----------------
    public int OperationTimeout { get; set; } = 1000;
    public bool Available => _rx.Reader.TryPeek(out _);
    public string Name => "FakeMeter";
    public bool IsConnected { get; private set; }
    public void Connect() => IsConnected = true;
    public Task ConnectAsync() { IsConnected = true; return Task.CompletedTask; }
    public void Close() => IsConnected = false;
    public Task CloseAsync() { IsConnected = false; return Task.CompletedTask; }
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public void Flush() { while (_rx.Reader.TryRead(out _)) { } }

    public byte Read() => ReadAsync().AsTask().GetAwaiter().GetResult();
    public int Read(byte[] data) => ReadAsync(data).AsTask().GetAwaiter().GetResult();

    public async ValueTask<byte> ReadAsync(CancellationToken ct = default)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(OperationTimeout);
        try { return await _rx.Reader.ReadAsync(cts.Token); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new TimeoutException("FakeMeter: timeout"); }
    }

    public async ValueTask<int> ReadAsync(byte[] data, CancellationToken ct = default)
    {
        for (int i = 0; i < data.Length; i++) data[i] = await ReadAsync(ct);
        return data.Length;
    }

    public byte[] ReadUntil(string str) => throw new NotSupportedException();
    public byte[] ReadUntil(char ch) => throw new NotSupportedException();
    public byte[] ReadUntil(byte searchByte) => throw new NotSupportedException();
    public byte[] ReadUntil(byte[] searchBytes) => throw new NotSupportedException();
    public Task<byte[]> ReadUntilAsync(string str) => throw new NotSupportedException();
    public Task<byte[]> ReadUntilAsync(char ch) => throw new NotSupportedException();
    public Task<byte[]> ReadUntilAsync(byte searchByte) => throw new NotSupportedException();
    public Task<byte[]> ReadUntilAsync(byte[] searchBytes, CancellationToken ct = default) => throw new NotSupportedException();

    public void Write(byte[] data) => WriteAsync(data).GetAwaiter().GetResult();

    public Task WriteAsync(byte[] data)
    {
        if (data.Length < 9 || data[0] != 0x7E || data[^1] != 0x7E)
            throw new InvalidOperationException("Mijoz to'liq kadr yozmadi: " + Convert.ToHexString(data));
        var frame = HdlcFrame.Decode(data.AsSpan(1, data.Length - 2));
        ReceivedFrames.Add(frame);
        if (DropNextFrames > 0) { DropNextFrames--; return Task.CompletedTask; }
        Handle(frame);
        return Task.CompletedTask;
    }

    /// <summary>Mijozga qo'shimcha xom baytlar (masalan, boshqa manzilga kadr).</summary>
    public void Inject(byte[] bytes) { foreach (var b in bytes) _rx.Writer.TryWrite(b); }

    // ---------------- HDLC ----------------
    private void Send(byte control, byte[] info, bool segmented = false)
    {
        Inject(Noise);
        Inject(new HdlcFrame
        {
            Destination = _clientAddress,
            Source = _serverAddress,
            Control = control,
            Information = info,
            Segmented = segmented,
        }.Encode());
    }

    private void Handle(HdlcFrame frame)
    {
        if (!frame.Destination.AsSpan().SequenceEqual(_serverAddress))
            return; // boshqa hisoblagichga
        switch (frame.Kind)
        {
            case HdlcFrameKind.Snrm:
                _ns = _nr = 0;
                HdlcConnected = true;
                Associated = false;
                byte[] p = [0x05, 0x01, (byte)MaxInfoTransmit, 0x06, 0x01, (byte)MaxInfoReceive,
                            0x07, 0x04, 0, 0, 0, 1, 0x08, 0x04, 0, 0, 0, 1];
                Send(HdlcFrame.UaControl, [0x81, 0x80, (byte)p.Length, .. p]);
                break;
            case HdlcFrameKind.Disc:
                HdlcConnected = false;
                Associated = false;
                Send(HdlcFrame.UaControl, []);
                break;
            case HdlcFrameKind.ReceiveReady:
                if (_pendingSegments.Count > 0 && frame.ReceiveSequence == _ns) SendNextSegment();
                break;
            case HdlcFrameKind.Information:
                if (!HdlcConnected) { Send(HdlcFrame.DmControl, []); return; }
                if (frame.SendSequence != _nr)
                    throw new InvalidOperationException($"FakeMeter: N(S)={frame.SendSequence}, kutilgan {_nr}");
                _nr = (_nr + 1) & 7;
                _incomingSegments.AddRange(frame.Information);
                if (frame.Segmented)
                {
                    Send(HdlcFrame.ReceiveReadyControl(_nr), []);
                    return;
                }
                var info = _incomingSegments.ToArray();
                _incomingSegments.Clear();
                if (info[0] != 0xE6 || info[1] != 0xE6 || info[2] != 0x00)
                    throw new InvalidOperationException("FakeMeter: LLC sarlavhasi yo'q");
                var apdu = info[3..];
                ReceivedApdus.Add(apdu);
                byte[] response = [0xE6, 0xE7, 0x00, .. HandleApdu(apdu)];
                for (int o = 0; o < response.Length; o += MaxInfoTransmit)
                    _pendingSegments.Enqueue(response[o..Math.Min(response.Length, o + MaxInfoTransmit)]);
                SendNextSegment();
                break;
        }
    }

    private void SendNextSegment()
    {
        var segment = _pendingSegments.Dequeue();
        Send(HdlcFrame.InformationControl(_ns, _nr), segment, segmented: _pendingSegments.Count > 0);
        _ns = (_ns + 1) & 7;
    }

    // ---------------- xDLMS ----------------
    private byte[] HandleApdu(byte[] apdu)
    {
        switch (apdu[0])
        {
            case 0x60: return HandleAarq(apdu);
            case 0x62: Associated = false; return [0x63, 0x03, 0x80, 0x01, 0x00];
        }
        if (!Associated) return [0xD8, 0x01, 0x01];
        return apdu[0] switch
        {
            0xC0 => HandleGet(apdu),
            0xC3 => HandleAction(apdu),
            _ => [0xD8, 0x02, 0x02],
        };
    }

    private byte[] HandleAarq(byte[] apdu)
    {
        if (Password is not null)
        {
            int i = Array.IndexOf(apdu, (byte)0xAC);
            bool ok = i > 0 && apdu.AsSpan(i + 4, apdu[i + 3]).SequenceEqual(Password);
            if (!ok)
                // result rejected-permanent, diagnostic authentication-failure (13)
                return Hex.B("61 1F A1 09 06 07 60 85 74 05 08 01 01 A2 03 02 01 01 A3 05 A1 03 02 01 0D BE 06 04 04 0E 01 06 00");
        }
        Associated = true;
        uint c = (uint)Conformance;
        return
        [
            0x61, 0x29,
            0xA1, 0x09, 0x06, 0x07, 0x60, 0x85, 0x74, 0x05, 0x08, 0x01, 0x01,
            0xA2, 0x03, 0x02, 0x01, 0x00,
            0xA3, 0x05, 0xA1, 0x03, 0x02, 0x01, 0x00,
            0xBE, 0x10, 0x04, 0x0E, 0x08, 0x00, 0x06, 0x5F, 0x1F, 0x04, 0x00,
            (byte)(c >> 16), (byte)(c >> 8), (byte)c, 0x04, 0xC8, 0x00, 0x07,
        ];
    }

    private static (CosemAttribute Attribute, SelectiveAccess? Access) ReadDescriptor(ref AxdrReader r)
    {
        ushort cls = r.ReadUInt16();
        var obis = ObisCode.FromBytes(r.ReadBytes(6));
        sbyte attr = unchecked((sbyte)r.ReadByte());
        SelectiveAccess? access = null;
        if (r.ReadByte() != 0)
        {
            byte selector = r.ReadByte();
            access = new SelectiveAccess(selector, r.ReadData());
        }
        return (new CosemAttribute(cls, obis, attr), access);
    }

    private void WriteResult(AxdrWriter w, CosemAttribute a, SelectiveAccess? access)
    {
        if (Errors.TryGetValue(a, out var dar)) { w.WriteByte(1).WriteByte((byte)dar); return; }
        DlmsData? value = access is not null && SelectiveHandler is not null ? SelectiveHandler(a, access)
            : Objects.TryGetValue(a, out var v) ? v : null;
        if (value is null) { w.WriteByte(1).WriteByte((byte)DataAccessResult.ObjectUndefined); return; }
        w.WriteByte(0).WriteData(value);
    }

    private byte[] HandleGet(byte[] apdu)
    {
        var r = new AxdrReader(apdu);
        r.ReadByte();
        byte kind = r.ReadByte();
        byte iid = r.ReadByte();
        switch (kind)
        {
            case 1:
            {
                var (a, access) = ReadDescriptor(ref r);
                var w = new AxdrWriter();
                WriteResult(w, a, access);
                var result = w.ToArray();
                if (result[0] == 0 && result.Length - 1 > BlockSize)
                    return StartBlocks(iid, result[1..]);
                return [0xC4, 0x01, iid, .. result];
            }
            case 3:
            {
                int count = r.ReadLength();
                var w = new AxdrWriter();
                w.WriteLength(count);
                for (int i = 0; i < count; i++)
                {
                    var (a, access) = ReadDescriptor(ref r);
                    WriteResult(w, a, access);
                }
                var list = w.ToArray();
                if (list.Length > BlockSize) return StartBlocks(iid, list);
                return [0xC4, 0x03, iid, .. list];
            }
            case 2:
            {
                uint block = r.ReadUInt32();
                if (_blockSource is null || block != _blockNumber)
                    return [0xC4, 0x02, iid, 0x01, 0, 0, 0, 0, 0x01, (byte)DataAccessResult.NoLongGetInProgress];
                return NextBlock();
            }
        }
        return [0xD8, 0x02, 0x02];
    }

    private byte[] StartBlocks(byte iid, byte[] raw)
    {
        _blockSource = raw;
        _blockOffset = 0;
        _blockNumber = 0;
        _blockInvokeId = iid;
        return NextBlock();
    }

    private byte[] NextBlock()
    {
        var source = _blockSource!;
        int size = Math.Min(BlockSize, source.Length - _blockOffset);
        bool last = _blockOffset + size >= source.Length;
        _blockNumber++;
        var w = new AxdrWriter();
        w.WriteByte(0xC4).WriteByte(0x02).WriteByte(_blockInvokeId).WriteByte(last ? (byte)1 : (byte)0)
            .WriteUInt32(_blockNumber).WriteByte(0).WriteLength(size).WriteBytes(source.AsSpan(_blockOffset, size));
        _blockOffset += size;
        if (last) _blockSource = null;
        return w.ToArray();
    }

    private byte[] HandleAction(byte[] apdu)
    {
        var r = new AxdrReader(apdu);
        r.ReadByte(); r.ReadByte();
        byte iid = r.ReadByte();
        ushort cls = r.ReadUInt16();
        var obis = ObisCode.FromBytes(r.ReadBytes(6));
        sbyte m = unchecked((sbyte)r.ReadByte());
        DlmsData? param = r.ReadByte() != 0 ? r.ReadData() : null;
        var result = ActionHandler?.Invoke(new CosemMethod(cls, obis, m), param) ?? ActionResult.ObjectUndefined;
        return [0xC7, 0x01, iid, (byte)result, 0x00];
    }
}
