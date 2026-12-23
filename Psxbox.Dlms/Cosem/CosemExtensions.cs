using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Data;

namespace Psxbox.Dlms.Cosem;

/// <summary>Register (3), ExtendedRegister (4), DemandRegister (5) qiymati scaler/unit bilan.</summary>
public sealed record RegisterValue(DlmsData Raw, sbyte Scaler, byte Unit)
{
    /// <summary>Raqamli qiymat × 10^scaler; qiymat raqam bo'lmasa null.</summary>
    public double? Value => Raw.IsNumeric ? Raw.ToDouble() * Math.Pow(10, Scaler) : null;
}

/// <summary>ProfileGeneric capture_objects elementi.</summary>
public sealed record CaptureObject(ushort ClassId, ObisCode LogicalName, sbyte AttributeIndex, ushort DataIndex)
{
    public CosemAttribute Attribute => new(ClassId, LogicalName, AttributeIndex);

    internal DlmsData ToData() => DlmsData.Structure(
        DlmsData.UInt16(ClassId), DlmsData.OctetString(LogicalName.ToBytes()),
        DlmsData.Int8(AttributeIndex), DlmsData.UInt16(DataIndex));

    internal static CaptureObject FromData(DlmsData d)
    {
        var i = d.Items;
        if (i.Count < 4) throw new DlmsFormatException($"capture_object elementi noto'g'ri: {d}");
        return new CaptureObject((ushort)i[0].ToInt64(), i[1].ToObisCode(), (sbyte)i[2].ToInt64(), (ushort)i[3].ToInt64());
    }
}

/// <summary>Ko'p ishlatiladigan COSEM obyektlari uchun yordamchilar.</summary>
public static class CosemExtensions
{
    /// <summary>Hisoblagich soati (Clock 0.0.1.0.0.255).</summary>
    public static readonly ObisCode ClockObis = new(0, 0, 1, 0, 0, 255);

    /// <summary>Profil oralig'i uchun odatiy restricting object: Clock, atribut 2.</summary>
    public static readonly CaptureObject ClockColumn = new(CosemClass.Clock, ClockObis, 2, 0);

    /// <summary>Data (1) obyekti qiymati (atribut 2).</summary>
    public static Task<DlmsData> ReadDataAsync(this DlmsClient client, ObisCode obis, CancellationToken ct = default)
        => client.GetAsync(new CosemAttribute(CosemClass.Data, obis, 2), ct);

    /// <summary>
    /// Register qiymati (atribut 2) va scaler_unit (atribut 3). Hisoblagich ro'yxatni qo'llasa
    /// bitta GET-with-list bilan o'qiladi.
    /// </summary>
    public static async Task<RegisterValue> ReadRegisterAsync(this DlmsClient client, ObisCode obis,
        CancellationToken ct = default, ushort classId = CosemClass.Register)
    {
        var results = await client.GetListAsync(
            [new CosemAttribute(classId, obis, 2), new CosemAttribute(classId, obis, 3)], ct).ConfigureAwait(false);
        var value = results[0].GetValueOrThrow($"{obis} qiymati");
        var (scaler, unit) = ParseScalerUnit(results[1].GetValueOrThrow($"{obis} scaler_unit"));
        return new RegisterValue(value, scaler, unit);
    }

    /// <summary>scaler_unit (Register atributi 3; DemandRegister uchun 4).</summary>
    public static async Task<(sbyte Scaler, byte Unit)> ReadScalerUnitAsync(this DlmsClient client, ObisCode obis,
        ushort classId = CosemClass.Register, CancellationToken ct = default)
    {
        sbyte attribute = classId == CosemClass.DemandRegister ? (sbyte)4 : (sbyte)3;
        var data = await client.GetAsync(new CosemAttribute(classId, obis, attribute), ct).ConfigureAwait(false);
        return ParseScalerUnit(data);
    }

    public static (sbyte Scaler, byte Unit) ParseScalerUnit(DlmsData data)
    {
        if (data.Type != DlmsDataType.Structure || data.Items.Count < 2)
            throw new DlmsFormatException($"scaler_unit structure{{integer, enum}} bo'lishi kerak: {data}");
        return ((sbyte)data.Items[0].ToInt64(), (byte)data.Items[1].ToInt64());
    }

    /// <summary>Hisoblagich vaqti (Clock atribut 2).</summary>
    public static async Task<DlmsDateTime> ReadClockAsync(this DlmsClient client, CancellationToken ct = default)
    {
        var data = await client.GetAsync(new CosemAttribute(CosemClass.Clock, ClockObis, 2), ct).ConfigureAwait(false);
        return data.ToDateTime();
    }

    /// <summary>ProfileGeneric capture_objects (atribut 3).</summary>
    public static async Task<IReadOnlyList<CaptureObject>> ReadCaptureObjectsAsync(this DlmsClient client,
        ObisCode profile, CancellationToken ct = default)
    {
        var data = await client.GetAsync(new CosemAttribute(CosemClass.ProfileGeneric, profile, 3), ct).ConfigureAwait(false);
        if (data.Type != DlmsDataType.Array) throw new DlmsFormatException($"capture_objects array bo'lishi kerak: {data.Type}");
        return data.Items.Select(CaptureObject.FromData).ToList();
    }

    /// <summary>
    /// range_descriptor (selector 1) parametri: restricting object, from, to, tanlangan ustunlar
    /// (bo'sh — hammasi).
    /// </summary>
    public static SelectiveAccess RangeDescriptor(DlmsDateTime from, DlmsDateTime to,
        CaptureObject? restrictingObject = null, IReadOnlyList<CaptureObject>? selectedValues = null)
        => new(1, DlmsData.Structure(
            (restrictingObject ?? ClockColumn).ToData(),
            DlmsData.OctetString(from.ToBytes()),
            DlmsData.OctetString(to.ToBytes()),
            DlmsData.Array((selectedValues ?? []).Select(c => c.ToData()))));

    /// <summary>
    /// ProfileGeneric buffer (atribut 2) ni vaqt oralig'i bo'yicha o'qiydi. Har qator — ustunlar ro'yxati
    /// (capture_objects tartibida). Sanalar <see cref="DlmsClientSettings.DeviationMode"/> va
    /// <see cref="DlmsClientSettings.RangeIncludesDeviation"/> bo'yicha kodlanadi.
    /// </summary>
    public static async Task<IReadOnlyList<IReadOnlyList<DlmsData>>> ReadProfileByRangeAsync(this DlmsClient client,
        ObisCode profile, DateTimeOffset from, DateTimeOffset to, CancellationToken ct = default,
        CaptureObject? restrictingObject = null, IReadOnlyList<CaptureObject>? selectedValues = null)
    {
        var s = client.Settings;
        var access = RangeDescriptor(
            DlmsDateTime.FromDateTimeOffset(from, s.RangeIncludesDeviation, s.DeviationMode),
            DlmsDateTime.FromDateTimeOffset(to, s.RangeIncludesDeviation, s.DeviationMode),
            restrictingObject, selectedValues);
        var data = await client.GetAsync(new CosemAttribute(CosemClass.ProfileGeneric, profile, 2), access, ct).ConfigureAwait(false);
        return ToRows(data);
    }

    /// <summary>ProfileGeneric buffer'ini qatorlarga ajratadi (array of structure).</summary>
    public static IReadOnlyList<IReadOnlyList<DlmsData>> ToRows(DlmsData buffer)
    {
        if (buffer.IsNull) return [];
        if (buffer.Type != DlmsDataType.Array) throw new DlmsFormatException($"Profil buffer'i array bo'lishi kerak: {buffer.Type}");
        return buffer.Items.Select(row => row.Type == DlmsDataType.Structure ? row.Items : (IReadOnlyList<DlmsData>)[row]).ToList();
    }

    /// <summary>DisconnectControl (70): remote_disconnect (metod 1).</summary>
    public static Task RemoteDisconnectAsync(this DlmsClient client, ObisCode obis, CancellationToken ct = default)
        => client.ActionAsync(new CosemMethod(CosemClass.DisconnectControl, obis, 1), DlmsData.Int8(0), ct);

    /// <summary>DisconnectControl (70): remote_reconnect (metod 2).</summary>
    public static Task RemoteReconnectAsync(this DlmsClient client, ObisCode obis, CancellationToken ct = default)
        => client.ActionAsync(new CosemMethod(CosemClass.DisconnectControl, obis, 2), DlmsData.Int8(0), ct);
}
