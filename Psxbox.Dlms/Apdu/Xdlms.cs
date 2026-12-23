using Psxbox.Dlms.Data;

namespace Psxbox.Dlms.Apdu;

/// <summary>
/// Selective access (Blue Book): selector va parametr. ProfileGeneric uchun 1 — range_descriptor,
/// 2 — entry_descriptor.
/// </summary>
public sealed record SelectiveAccess(byte Selector, DlmsData Parameters);

/// <summary>Get-Data-Result: qiymat yoki xato kodi.</summary>
public readonly record struct DlmsGetResult(DlmsData? Value, DataAccessResult Result)
{
    public bool IsSuccess => Result == DataAccessResult.Success;

    /// <summary>Qiymatni qaytaradi yoki <see cref="DlmsAccessException"/>.</summary>
    public DlmsData GetValueOrThrow(object? reference = null)
        => IsSuccess ? Value! : throw new DlmsAccessException(Result, $"Hisoblagich {reference} ni bermadi: {Result}.");
}

internal enum GetResponseKind { Normal = 1, WithDataBlock = 2, WithList = 3 }

internal sealed class GetResponse
{
    public GetResponseKind Kind { get; init; }
    public byte InvokeId { get; init; }
    /// <summary>Normal: natija.</summary>
    public DlmsGetResult Result { get; init; }
    /// <summary>WithList: natijalar.</summary>
    public IReadOnlyList<DlmsGetResult> Results { get; init; } = [];
    /// <summary>WithDataBlock maydonlari.</summary>
    public bool LastBlock { get; init; }
    public uint BlockNumber { get; init; }
    public byte[] RawData { get; init; } = [];
}

/// <summary>xDLMS LN xizmatlari (GET, ACTION) — kodlash va tahlil.</summary>
internal static class Xdlms
{
    public const byte TagGetRequest = 0xC0;
    public const byte TagActionRequest = 0xC3;
    public const byte TagGetResponse = 0xC4;
    public const byte TagActionResponse = 0xC7;
    public const byte TagExceptionResponse = 0xD8;
    public const byte TagConfirmedServiceError = 0x0E;

    // ====================== GET ======================

    public static byte[] GetNormal(byte invokeId, CosemAttribute attribute, SelectiveAccess? access)
    {
        var w = new AxdrWriter();
        w.WriteByte(TagGetRequest).WriteByte(1).WriteByte(invokeId);
        WriteAttributeWithSelection(w, attribute, access);
        return w.ToArray();
    }

    public static byte[] GetNext(byte invokeId, uint blockNumber)
        => new AxdrWriter(7).WriteByte(TagGetRequest).WriteByte(2).WriteByte(invokeId).WriteUInt32(blockNumber).ToArray();

    public static byte[] GetWithList(byte invokeId, IReadOnlyList<(CosemAttribute Attribute, SelectiveAccess? Access)> items)
    {
        var w = new AxdrWriter();
        w.WriteByte(TagGetRequest).WriteByte(3).WriteByte(invokeId).WriteLength(items.Count);
        foreach (var (attribute, access) in items) WriteAttributeWithSelection(w, attribute, access);
        return w.ToArray();
    }

    private static void WriteAttributeWithSelection(AxdrWriter w, CosemAttribute a, SelectiveAccess? access)
    {
        w.WriteUInt16(a.ClassId).WriteObis(a.LogicalName).WriteByte(unchecked((byte)a.AttributeId));
        if (access is null) w.WriteByte(0);
        else w.WriteByte(1).WriteByte(access.Selector).WriteData(access.Parameters);
    }

    public static GetResponse ParseGetResponse(ReadOnlySpan<byte> apdu)
    {
        ThrowIfError(apdu);
        var r = new AxdrReader(apdu);
        if (r.ReadByte() != TagGetResponse)
            throw new DlmsFormatException($"GET javobi kutilgan edi, 0x{apdu[0]:X2} keldi.");
        var kind = (GetResponseKind)r.ReadByte();
        byte invokeId = r.ReadByte();
        switch (kind)
        {
            case GetResponseKind.Normal:
                return new GetResponse { Kind = kind, InvokeId = invokeId, Result = ReadGetDataResult(ref r) };
            case GetResponseKind.WithDataBlock:
            {
                bool last = r.ReadByte() != 0;
                uint block = r.ReadUInt32();
                byte choice = r.ReadByte();
                if (choice == 0)
                {
                    int len = r.ReadLength();
                    return new GetResponse { Kind = kind, InvokeId = invokeId, LastBlock = last, BlockNumber = block, RawData = r.ReadBytes(len).ToArray() };
                }
                var dar = (DataAccessResult)r.ReadByte();
                return new GetResponse
                {
                    Kind = kind, InvokeId = invokeId, LastBlock = last, BlockNumber = block,
                    Result = new DlmsGetResult(null, dar),
                };
            }
            case GetResponseKind.WithList:
                return new GetResponse { Kind = kind, InvokeId = invokeId, Results = ReadGetDataResultList(ref r) };
            default:
                throw new DlmsFormatException($"Noma'lum GET javob turi {(byte)kind}.");
        }
    }

    public static DlmsGetResult ReadGetDataResult(ref AxdrReader r)
    {
        byte choice = r.ReadByte();
        return choice switch
        {
            0 => new DlmsGetResult(r.ReadData(), DataAccessResult.Success),
            1 => new DlmsGetResult(null, (DataAccessResult)r.ReadByte()),
            _ => throw new DlmsFormatException($"Get-Data-Result: noma'lum tanlov {choice}."),
        };
    }

    public static IReadOnlyList<DlmsGetResult> ReadGetDataResultList(ref AxdrReader r)
    {
        int count = r.ReadLength();
        var results = new DlmsGetResult[count];
        for (int i = 0; i < count; i++) results[i] = ReadGetDataResult(ref r);
        return results;
    }

    // ====================== ACTION ======================

    public static byte[] ActionNormal(byte invokeId, CosemMethod method, DlmsData? parameters)
    {
        var w = new AxdrWriter();
        w.WriteByte(TagActionRequest).WriteByte(1).WriteByte(invokeId)
            .WriteUInt16(method.ClassId).WriteObis(method.LogicalName).WriteByte(unchecked((byte)method.MethodId));
        if (parameters is null) w.WriteByte(0);
        else w.WriteByte(1).WriteData(parameters);
        return w.ToArray();
    }

    public static (byte InvokeId, ActionResult Result, DlmsGetResult? ReturnParameters) ParseActionResponse(ReadOnlySpan<byte> apdu)
    {
        ThrowIfError(apdu);
        var r = new AxdrReader(apdu);
        if (r.ReadByte() != TagActionResponse)
            throw new DlmsFormatException($"ACTION javobi kutilgan edi, 0x{apdu[0]:X2} keldi.");
        byte kind = r.ReadByte();
        if (kind != 1) throw new DlmsFormatException($"ACTION javob turi {kind} qo'llanmaydi (faqat normal).");
        byte invokeId = r.ReadByte();
        var result = (ActionResult)r.ReadByte();
        DlmsGetResult? ret = null;
        if (!r.End && r.ReadByte() != 0) ret = ReadGetDataResult(ref r);
        return (invokeId, result, ret);
    }

    // ====================== XATOLAR ======================

    public static void ThrowIfError(ReadOnlySpan<byte> apdu)
    {
        if (apdu.IsEmpty) throw new DlmsFormatException("Bo'sh javob APDU.");
        if (apdu[0] is TagExceptionResponse or TagConfirmedServiceError) ThrowException(apdu);
    }

    public static void ThrowException(ReadOnlySpan<byte> apdu)
    {
        if (apdu[0] == TagExceptionResponse && apdu.Length >= 3)
        {
            string state = apdu[1] switch { 1 => "service-not-allowed", 2 => "service-unknown", _ => apdu[1].ToString() };
            string service = apdu[2] switch
            {
                1 => "operation-not-possible",
                2 => "service-not-supported",
                3 => "other-reason",
                4 => "pdu-too-long",
                5 => "deciphering-error",
                6 => "invocation-counter-error",
                _ => apdu[2].ToString(),
            };
            throw new DlmsServiceException($"Hisoblagich exception-response qaytardi: {state}, {service}.");
        }
        throw new DlmsServiceException($"Hisoblagich xizmat xatosini qaytardi: {Convert.ToHexString(apdu)}.");
    }
}
