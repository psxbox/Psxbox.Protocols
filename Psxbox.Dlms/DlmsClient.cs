using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;
using Psxbox.Streams;

namespace Psxbox.Dlms;

/// <summary>
/// DLMS/COSEM mijozi (LN referencing, shifrlashsiz): assotsiatsiya (AARQ/AARE, None/LLS), GET
/// (normal, with-list, blokli uzatish), ACTION. Faqat asinxron; bir vaqtda bitta so'rov.
/// </summary>
/// <example>
/// <code>
/// var settings = DlmsClientSettings.ForHdlc(17, 1, 12345, DlmsAuthentication.Low, "00000000");
/// await using var client = new DlmsClient(stream, settings, logger);
/// await client.ConnectAsync(ct);
/// var energy = await client.ReadRegisterAsync("1.0.1.8.0.255", ct);
/// </code>
/// </example>
public sealed class DlmsClient : IAsyncDisposable
{
    private readonly IDlmsTransport _transport;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private int _invokeId;

    public DlmsClient(IStream stream, DlmsClientSettings settings, ILogger? logger = null)
        : this(new HdlcTransport(stream, settings.Hdlc, logger), settings, logger)
    {
    }

    public DlmsClient(IDlmsTransport transport, DlmsClientSettings settings, ILogger? logger = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? NullLogger.Instance;
        _transport.RetryCount = settings.RetryCount;
    }

    public DlmsClientSettings Settings { get; }

    /// <summary>AARE da kelishilgan parametrlar; ulanmagan bo'lsa null.</summary>
    public AssociationInfo? Association { get; private set; }

    public bool IsConnected => Association is not null;

    // ====================== ULANISH ======================

    /// <summary>Kanalni ochadi (HDLC SNRM) va assotsiatsiya o'rnatadi (AARQ).</summary>
    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            Association = null;
            await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
            var aarq = Acse.BuildAarq(Settings.Authentication, Settings.Password,
                Settings.ProposedConformance, Settings.MaxReceivePduSize);
            var aare = await _transport.SendReceiveAsync(aarq, cancellationToken).ConfigureAwait(false);
            Association = Acse.ParseAare(aare);
            _logger.LogDebug("DLMS assotsiatsiya o'rnatildi: conformance 0x{Conformance:X6}, server max PDU {MaxPdu}",
                (uint)Association.NegotiatedConformance, Association.ServerMaxReceivePduSize);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Assotsiatsiyani tugatadi (ixtiyoriy RLRQ) va kanalni yopadi (DISC).</summary>
    public async Task DisconnectAsync(CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Association is not null && Settings.SendReleaseRequest)
            {
                try
                {
                    var response = await _transport.SendReceiveAsync(Acse.BuildRlrq(), cancellationToken).ConfigureAwait(false);
                    if (!Acse.IsRlre(response)) _logger.LogDebug("RLRQ ga RLRE kelmadi.");
                }
                catch (Exception ex) when (ex is TimeoutException or DlmsException)
                {
                    _logger.LogDebug("RLRQ xatosi: {Error}", ex.Message);
                }
            }
            Association = null;
            await _transport.CloseAsync(cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Association is null) return;
        try
        {
            await DisconnectAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogDebug("Uzishda xato: {Error}", ex.Message);
        }
    }

    // ====================== GET ======================

    /// <summary>Bitta atributni o'qiydi. Hisoblagich bermasa <see cref="DlmsAccessException"/>.</summary>
    public async Task<DlmsData> GetAsync(CosemAttribute attribute, SelectiveAccess? access = null,
        CancellationToken cancellationToken = default)
    {
        var result = await GetResultAsync(attribute, access, cancellationToken).ConfigureAwait(false);
        return result.GetValueOrThrow(attribute);
    }

    public Task<DlmsData> GetAsync(CosemAttribute attribute, CancellationToken cancellationToken)
        => GetAsync(attribute, null, cancellationToken);

    /// <summary>Bitta atribut: natija yoki xato kodi (exception'siz).</summary>
    public async Task<DlmsGetResult> GetResultAsync(CosemAttribute attribute, SelectiveAccess? access = null,
        CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            byte iid = NextInvokeId();
            var response = await RequestGetAsync(Xdlms.GetNormal(iid, attribute, access), iid, cancellationToken).ConfigureAwait(false);
            return response switch
            {
                GetResponse { Kind: GetResponseKind.Normal } r => r.Result,
                GetBlockResult b => b.Error ?? DecodeData(b.Data),
                _ => throw new DlmsFormatException("GET normal so'roviga ro'yxat javobi keldi."),
            };
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>
    /// Bir nechta atribut (GET-with-list). Hisoblagich multiple-references'ni qo'llamasa yoki
    /// ro'yxat javobi kelmasa, atributlar birma-bir o'qiladi. Natijalar so'rov tartibida.
    /// </summary>
    public async Task<IReadOnlyList<DlmsGetResult>> GetListAsync(IReadOnlyList<CosemAttribute> attributes,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(attributes);
        var results = new List<DlmsGetResult>(attributes.Count);
        if (attributes.Count == 0) return results;

        bool useList = attributes.Count > 1 && Association is { } a
            && a.NegotiatedConformance.HasFlag(Conformance.MultipleReferences);
        if (!useList)
        {
            foreach (var attribute in attributes)
                results.Add(await GetResultAsync(attribute, null, cancellationToken).ConfigureAwait(false));
            return results;
        }

        int chunkSize = Math.Max(1, Settings.MaxListCount);
        for (int offset = 0; offset < attributes.Count; offset += chunkSize)
        {
            var chunk = attributes.Skip(offset).Take(chunkSize).Select(x => (x, (SelectiveAccess?)null)).ToList();
            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                EnsureConnected();
                byte iid = NextInvokeId();
                var response = await RequestGetAsync(Xdlms.GetWithList(iid, chunk), iid, cancellationToken).ConfigureAwait(false);
                IReadOnlyList<DlmsGetResult> part = response switch
                {
                    GetResponse { Kind: GetResponseKind.WithList } r => r.Results,
                    GetBlockResult { Error: { } error } => Enumerable.Repeat(error, chunk.Count).ToList(),
                    GetBlockResult b => DecodeList(b.Data),
                    _ => throw new DlmsFormatException("GET-with-list so'roviga normal javob keldi."),
                };
                if (part.Count != chunk.Count)
                    throw new DlmsFormatException($"GET-with-list: {chunk.Count} so'raldi, {part.Count} natija keldi.");
                results.AddRange(part);
            }
            finally
            {
                _lock.Release();
            }
        }
        return results;
    }

    /// <summary>Blokli javob yig'indisi (raw-data) yoki blok xatosi.</summary>
    private sealed record GetBlockResult(byte[] Data, DlmsGetResult? Error);

    /// <summary>GET so'rovini yuboradi; blokli javob bo'lsa barcha bloklarni yig'adi.</summary>
    private async Task<object> RequestGetAsync(byte[] request, byte invokeId, CancellationToken ct)
    {
        var apdu = await _transport.SendReceiveAsync(request, ct).ConfigureAwait(false);
        var response = Xdlms.ParseGetResponse(apdu);
        CheckInvokeId(response.InvokeId, invokeId);
        if (response.Kind != GetResponseKind.WithDataBlock) return response;

        var buffer = new List<byte>();
        uint expected = 1;
        while (true)
        {
            if (response.BlockNumber != expected)
                throw new DlmsFormatException($"Blok raqami {response.BlockNumber}, kutilgan {expected}.");
            if (!response.Result.IsSuccess)
                return new GetBlockResult([], response.Result);
            buffer.AddRange(response.RawData);
            if (response.LastBlock) return new GetBlockResult([.. buffer], null);

            _logger.LogTrace("GET blok {Block} olindi ({Bytes} bayt), keyingisi so'ralmoqda", expected, buffer.Count);
            apdu = await _transport.SendReceiveAsync(Xdlms.GetNext(invokeId, expected), ct).ConfigureAwait(false);
            response = Xdlms.ParseGetResponse(apdu);
            CheckInvokeId(response.InvokeId, invokeId);
            if (response.Kind != GetResponseKind.WithDataBlock)
                throw new DlmsFormatException("Blokli uzatish o'rtasida boshqa turdagi javob keldi.");
            expected++;
        }
    }

    private static DlmsGetResult DecodeData(byte[] data)
    {
        var r = new AxdrReader(data);
        return new DlmsGetResult(r.ReadData(), DataAccessResult.Success);
    }

    private static IReadOnlyList<DlmsGetResult> DecodeList(byte[] data)
    {
        var r = new AxdrReader(data);
        return Xdlms.ReadGetDataResultList(ref r);
    }

    // ====================== ACTION ======================

    /// <summary>
    /// Metodni chaqiradi. Muvaffaqiyatsiz bo'lsa <see cref="DlmsActionException"/>.
    /// Qaytarilgan parametr bo'lsa uni beradi, aks holda null.
    /// </summary>
    public async Task<DlmsData?> ActionAsync(CosemMethod method, DlmsData? parameters = null,
        CancellationToken cancellationToken = default)
    {
        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            EnsureConnected();
            byte iid = NextInvokeId();
            var apdu = await _transport.SendReceiveAsync(Xdlms.ActionNormal(iid, method, parameters), cancellationToken).ConfigureAwait(false);
            var (responseIid, result, ret) = Xdlms.ParseActionResponse(apdu);
            CheckInvokeId(responseIid, iid);
            if (result != ActionResult.Success)
                throw new DlmsActionException(result, $"Hisoblagich {method} metodini bajarmadi: {result}.");
            if (ret is { } r && !r.IsSuccess)
                throw new DlmsAccessException(r.Result, $"{method} natijasi olinmadi: {r.Result}.");
            return ret?.Value;
        }
        finally
        {
            _lock.Release();
        }
    }

    public Task<DlmsData?> ActionAsync(CosemMethod method, CancellationToken cancellationToken)
        => ActionAsync(method, null, cancellationToken);

    // ====================== YORDAMCHILAR ======================

    private void EnsureConnected()
    {
        if (Association is null) throw new DlmsException("DLMS assotsiatsiyasi o'rnatilmagan: avval ConnectAsync chaqiring.");
    }

    /// <summary>Invoke-Id-And-Priority: yuqori ustuvorlik (0x80) | tasdiqlanadigan (0x40) | id (0..15).</summary>
    private byte NextInvokeId()
    {
        _invokeId = (_invokeId + 1) & 0x0F;
        return (byte)(0xC0 | _invokeId);
    }

    private static void CheckInvokeId(byte received, byte sent)
    {
        if ((received & 0x0F) != (sent & 0x0F))
            throw new DlmsFormatException($"Javob boshqa so'rovga tegishli: invoke-id {received & 0x0F}, kutilgan {sent & 0x0F}.");
    }
}
