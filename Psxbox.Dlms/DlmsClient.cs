using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;
using Psxbox.Streams;
using System.Security.Cryptography;

namespace Psxbox.Dlms;

/// <summary>
/// DLMS/COSEM mijozi (LN referencing, shifrlashsiz): assotsiatsiya (AARQ/AARE, None/LLS/HLS), GET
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
    private readonly Func<int, IDlmsTransport>? _transportFactory;
    private readonly ILogger _logger;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private int _invokeId;

    // Shifrlangan assotsiatsiya holati
    private bool _ciphered;
    private byte[] _serverSystemTitle = [];
    private uint? _lastServerInvocationCounter;

    public DlmsClient(IStream stream, DlmsClientSettings settings, ILogger? logger = null)
        : this(new HdlcTransport(stream, settings.Hdlc, logger), settings, logger,
            clientAddress => new HdlcTransport(stream, settings.Hdlc.WithClientAddress(clientAddress), logger))
    {
    }

    /// <param name="transportFactory">
    /// Boshqa mijoz manzili bilan transport yaratish (invocation counter'ni public client orqali o'qish uchun).
    /// </param>
    public DlmsClient(IDlmsTransport transport, DlmsClientSettings settings, ILogger? logger = null,
        Func<int, IDlmsTransport>? transportFactory = null)
    {
        _transport = transport ?? throw new ArgumentNullException(nameof(transport));
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _logger = logger ?? NullLogger.Instance;
        _transportFactory = transportFactory;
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
            _ciphered = false;
            _lastServerInvocationCounter = null;
            var security = Settings.Security;
            var authentication = Settings.Authentication;
            Hls.EnsureSupported(authentication, ciphering: security is not null);
            if (security is not null)
            {
                security.Validate(Settings.ClientSystemTitle);
                if (security.ReadInvocationCounter)
                    await ReadInvocationCounterCoreAsync(security, cancellationToken).ConfigureAwait(false);
            }
            bool hls = Hls.IsHls(authentication);
            byte[]? clientChallenge = null;
            if (hls)
            {
                if (Settings.HlsChallengeLength is < 8 or > 64)
                    throw new ArgumentOutOfRangeException(nameof(Settings.HlsChallengeLength), "HLS challenge 8..64 bayt bo'lishi kerak.");
                if (authentication == DlmsAuthentication.HighSha256 && Settings.ClientSystemTitle is not { Length: 8 })
                    throw new ArgumentException("HighSha256 uchun 8 baytli ClientSystemTitle kerak.");
                clientChallenge = Settings.ChallengeFactory?.Invoke(Settings.HlsChallengeLength)
                    ?? RandomNumberGenerator.GetBytes(Settings.HlsChallengeLength);
            }

            await _transport.OpenAsync(cancellationToken).ConfigureAwait(false);
            var aarq = Acse.BuildAarq(authentication, hls ? clientChallenge : Settings.Password,
                Settings.ProposedConformance, Settings.MaxReceivePduSize, Settings.ClientSystemTitle,
                security is null ? null : Protect);
            var aare = await _transport.SendReceiveAsync(aarq, cancellationToken).ConfigureAwait(false);
            var association = Acse.ParseAare(aare, security is null ? null : UnprotectInitiate);
            if (security is not null)
            {
                _serverSystemTitle = association.ServerSystemTitle
                    ?? throw new DlmsCipheringException("Shifrlangan AARE da hisoblagich system title'i yo'q.");
                _ciphered = true;
            }
            if (association.ServerMechanism is { } m && m != authentication)
                _logger.LogWarning("Hisoblagich boshqa autentifikatsiya mexanizmini qaytardi: {Server} (so'ralgan {Requested})", m, authentication);
            else if (hls)
                _logger.LogDebug("HLS mexanizmi: {Mechanism}", association.ServerMechanism ?? authentication);

            if (hls)
                await CompleteHlsAsync(association, clientChallenge!, cancellationToken).ConfigureAwait(false);

            Association = association;
            _logger.LogDebug("DLMS assotsiatsiya o'rnatildi ({Authentication}): conformance 0x{Conformance:X6}, server max PDU {MaxPdu}",
                authentication, (uint)association.NegotiatedConformance, association.ServerMaxReceivePduSize);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>Association LN reply_to_HLS_authentication metodi (sinf 15, 0.0.40.0.0.255, metod 1).</summary>
    public static readonly CosemMethod ReplyToHlsAuthentication = new(CosemClass.AssociationLN, new ObisCode(0, 0, 40, 0, 0, 255), 1);

    /// <summary>
    /// HLS 3- va 4-qadam: f(StoC) ni hisoblagichga yuboradi va qaytgan f(CtoS) ni tekshiradi.
    /// </summary>
    private async Task CompleteHlsAsync(AssociationInfo association, byte[] clientChallenge, CancellationToken ct)
    {
        var mechanism = Settings.Authentication;
        var serverChallenge = association.ServerChallenge
            ?? throw new DlmsAuthenticationException("AARE da hisoblagich challenge'i (StoC) yo'q.");
        var serverTitle = association.ServerSystemTitle ?? [];
        if (mechanism == DlmsAuthentication.HighSha256 && serverTitle.Length == 0)
            throw new DlmsAuthenticationException("HighSha256: AARE da hisoblagich system title'i yo'q.");
        var clientTitle = Settings.ClientSystemTitle ?? [];

        var security = Settings.Security;
        byte[] reply = mechanism == DlmsAuthentication.HighGmac
            ? GloCipher.HlsGmac(serverChallenge, NextInvocationCounter(security!), clientTitle,
                security!.BlockCipherKey, security.AuthenticationKey)
            : Hls.ClientResponse(mechanism, Settings.Password, serverChallenge, clientChallenge,
                clientTitle, serverTitle, Settings.ManufacturerHlsFunction);

        DlmsData? result;
        try
        {
            result = await ActionCoreAsync(ReplyToHlsAuthentication, DlmsData.OctetString(reply), ct).ConfigureAwait(false);
        }
        catch (DlmsActionException ex)
        {
            string hint = association.ServerMechanism is { } m && m != mechanism
                ? $" Hisoblagich AARE da {m} mexanizmini ko'rsatdi."
                : "";
            throw new DlmsAuthenticationException($"Hisoblagich HLS javobini rad etdi ({ex.Result}): kalit yoki algoritm noto'g'ri.{hint}");
        }

        if (!Settings.VerifyServerHlsResponse) return;
        if (mechanism == DlmsAuthentication.HighGmac)
        {
            // Javob: SC ‖ IC_S ‖ GMAC(SC ‖ AK ‖ CtoS), IV = server system title ‖ IC_S
            var bytes = result?.Type == DlmsDataType.OctetString ? result.ToBytes() : [];
            if (bytes.Length != 5 + GloCipher.TagLength)
                throw new DlmsAuthenticationException("Hisoblagichning HLS-GMAC javobi noto'g'ri uzunlikda.");
            uint serverIc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(1));
            var expectedGmac = GloCipher.HlsGmac(clientChallenge, serverIc, serverTitle, security!.BlockCipherKey, security.AuthenticationKey);
            if (!CryptographicOperations.FixedTimeEquals(bytes, expectedGmac))
                throw new DlmsAuthenticationException("Hisoblagichning HLS-GMAC javobi mos kelmadi: hisoblagich haqiqiyligi tasdiqlanmadi.");
            return;
        }
        var expected = Hls.ExpectedServerResponse(mechanism, Settings.Password, serverChallenge, clientChallenge,
            clientTitle, serverTitle, Settings.ManufacturerHlsFunction);
        if (result is null || result.Type != DlmsDataType.OctetString || !result.ToBytes().AsSpan().SequenceEqual(expected))
            throw new DlmsAuthenticationException("Hisoblagichning HLS javobi (f(CtoS)) mos kelmadi: hisoblagich haqiqiyligi tasdiqlanmadi.");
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
        var apdu = await ExchangeAsync(request, ct).ConfigureAwait(false);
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
            apdu = await ExchangeAsync(Xdlms.GetNext(invokeId, expected), ct).ConfigureAwait(false);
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
            return await ActionCoreAsync(method, parameters, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _lock.Release();
        }
    }

    /// <summary>ACTION qulfsiz (chaqiruvchi qulfni ushlab turadi).</summary>
    private async Task<DlmsData?> ActionCoreAsync(CosemMethod method, DlmsData? parameters, CancellationToken cancellationToken)
    {
        byte iid = NextInvokeId();
        var apdu = await ExchangeAsync(Xdlms.ActionNormal(iid, method, parameters), cancellationToken).ConfigureAwait(false);
        var (responseIid, result, ret) = Xdlms.ParseActionResponse(apdu);
        CheckInvokeId(responseIid, iid);
        if (result != ActionResult.Success)
            throw new DlmsActionException(result, $"Hisoblagich {method} metodini bajarmadi: {result}.");
        if (ret is { } r && !r.IsSuccess)
            throw new DlmsAccessException(r.Result, $"{method} natijasi olinmadi: {r.Result}.");
        return ret?.Value;
    }

    public Task<DlmsData?> ActionAsync(CosemMethod method, CancellationToken cancellationToken)
        => ActionAsync(method, null, cancellationToken);

    // ====================== SHIFRLASH ======================

    /// <summary>xDLMS so'rovini yuboradi; shifrlangan assotsiatsiyada glo-ciphering qo'llaydi.</summary>
    private async Task<byte[]> ExchangeAsync(byte[] apdu, CancellationToken ct)
    {
        if (!_ciphered) return await _transport.SendReceiveAsync(apdu, ct).ConfigureAwait(false);
        var response = await _transport.SendReceiveAsync(Protect(apdu), ct).ConfigureAwait(false);
        if (response.Length > 0 && GloCipher.IsGloTag(response[0])) return Unprotect(response, _serverSystemTitle);
        return response; // masalan, ochiq exception-response
    }

    private byte[] Protect(byte[] apdu)
    {
        var security = Settings.Security!;
        return GloCipher.Protect(apdu, security.Policy, NextInvocationCounter(security), Settings.ClientSystemTitle,
            security.BlockCipherKey, security.AuthenticationKey);
    }

    private byte[] UnprotectInitiate(byte[] gloApdu, byte[]? serverSystemTitle)
        => Unprotect(gloApdu, serverSystemTitle ?? throw new DlmsCipheringException("Shifrlangan AARE da hisoblagich system title'i yo'q."));

    private byte[] Unprotect(byte[] gloApdu, byte[] serverSystemTitle)
    {
        var security = Settings.Security!;
        var (apdu, policy, ic) = GloCipher.Unprotect(gloApdu, serverSystemTitle, security.BlockCipherKey, security.AuthenticationKey);
        if (policy != security.Policy)
            _logger.LogDebug("Hisoblagich javobi boshqa xavfsizlik siyosati bilan: {Policy}", policy);
        if (_lastServerInvocationCounter is uint last && ic <= last)
            throw new DlmsCipheringException($"Hisoblagich invocation counter'i oshmadi ({ic} ≤ {last}): takroriy javob bo'lishi mumkin.");
        _lastServerInvocationCounter = ic;
        return apdu;
    }

    private static uint NextInvocationCounter(DlmsSecuritySettings security)
    {
        uint ic = security.InvocationCounter;
        if (ic == uint.MaxValue) throw new DlmsCipheringException("Invocation counter tugadi: kalitlarni almashtirish kerak.");
        security.InvocationCounter = ic + 1;
        return ic;
    }

    /// <summary>
    /// Invocation counter'ni public client (shifrlashsiz, parolsiz) orqali o'qiydi va
    /// <see cref="DlmsSecuritySettings.InvocationCounter"/> ni o'qilgan qiymat + 1 qiladi.
    /// </summary>
    private async Task ReadInvocationCounterCoreAsync(DlmsSecuritySettings security, CancellationToken ct)
    {
        if (_transportFactory is null)
            throw new InvalidOperationException("Invocation counter'ni o'qish uchun transport fabrikasi kerak (IStream konstruktori yoki transportFactory).");
        var publicSettings = new DlmsClientSettings
        {
            Hdlc = Settings.Hdlc.WithClientAddress(security.PublicClientAddress),
            RetryCount = Settings.RetryCount,
            ProposedConformance = Settings.ProposedConformance,
            MaxReceivePduSize = Settings.MaxReceivePduSize,
        };
        var publicClient = new DlmsClient(_transportFactory(security.PublicClientAddress), publicSettings, _logger);
        try
        {
            await publicClient.ConnectAsync(ct).ConfigureAwait(false);
            var value = await publicClient.GetAsync(new CosemAttribute(CosemClass.Data, security.InvocationCounterObis, 2), ct).ConfigureAwait(false);
            long counter = value.ToInt64();
            if (counter is < 0 or >= uint.MaxValue) throw new DlmsCipheringException($"Invocation counter noto'g'ri: {counter}.");
            security.InvocationCounter = (uint)counter + 1;
            _logger.LogDebug("Invocation counter o'qildi: {Counter}", counter);
        }
        finally
        {
            await publicClient.DisposeAsync().ConfigureAwait(false);
        }
    }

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
