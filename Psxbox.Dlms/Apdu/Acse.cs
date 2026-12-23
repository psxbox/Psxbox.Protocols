namespace Psxbox.Dlms.Apdu;

/// <summary>AARE dan olingan kelishilgan parametrlar.</summary>
public sealed record AssociationInfo(Conformance NegotiatedConformance, ushort ServerMaxReceivePduSize, byte DlmsVersion);

/// <summary>ACSE APDU'lari (AARQ/AARE, RLRQ) — LN referencing, shifrlashsiz.</summary>
internal static class Acse
{
    private const byte TagAarq = 0x60;
    private const byte TagAare = 0x61;
    private const byte TagRlrq = 0x62;
    private const byte TagRlre = 0x63;

    // joint-iso-ctt(2) country(16) country-name(756) identified-organization(5) DLMS-UA(8)
    private static readonly byte[] DlmsUaPrefix = [0x60, 0x85, 0x74, 0x05, 0x08];
    private const byte ContextLogicalNameNoCiphering = 1;
    private const byte MechanismLowLevelSecurity = 1;

    private const byte InitiateRequestTag = 0x01;
    private const byte InitiateResponseTag = 0x08;
    private const byte ConfirmedServiceErrorTag = 0x0E;
    private const byte DlmsVersion = 6;

    public static byte[] BuildAarq(DlmsAuthentication authentication, ReadOnlySpan<byte> password,
        Conformance conformance, ushort maxReceivePduSize)
    {
        var body = new List<byte>();

        // application-context-name [1]: OBJECT IDENTIFIER
        body.AddRange([0xA1, 0x09, 0x06, 0x07, .. DlmsUaPrefix, 0x01, ContextLogicalNameNoCiphering]);

        if (authentication == DlmsAuthentication.Low)
        {
            // sender-acse-requirements [10] IMPLICIT BIT STRING { authentication(0) }
            body.AddRange([0x8A, 0x02, 0x07, 0x80]);
            // mechanism-name [11] IMPLICIT OBJECT IDENTIFIER
            body.AddRange([0x8B, 0x07, .. DlmsUaPrefix, 0x02, MechanismLowLevelSecurity]);
            // calling-authentication-value [12] EXPLICIT CHOICE { charstring [0] }
            if (password.Length > 0x7D) throw new ArgumentException("Parol juda uzun.", nameof(password));
            body.AddRange([0xAC, (byte)(password.Length + 2), 0x80, (byte)password.Length]);
            body.AddRange(password);
        }

        // user-information [30] EXPLICIT OCTET STRING (xDLMS InitiateRequest)
        var initiate = BuildInitiateRequest(conformance, maxReceivePduSize);
        body.AddRange([0xBE, (byte)(initiate.Length + 2), 0x04, (byte)initiate.Length]);
        body.AddRange(initiate);

        if (body.Count > 0x7F) throw new InvalidOperationException("AARQ juda uzun.");
        return [TagAarq, (byte)body.Count, .. body];
    }

    private static byte[] BuildInitiateRequest(Conformance conformance, ushort maxReceivePduSize)
    {
        uint c = (uint)conformance;
        return
        [
            InitiateRequestTag,
            0x00,              // dedicated-key yo'q
            0x00,              // response-allowed: standart (TRUE)
            0x00,              // proposed-quality-of-service yo'q
            DlmsVersion,
            0x5F, 0x1F, 0x04, 0x00, (byte)(c >> 16), (byte)(c >> 8), (byte)c, // [APPLICATION 31] BIT STRING
            (byte)(maxReceivePduSize >> 8), (byte)maxReceivePduSize,
        ];
    }

    /// <summary>AARE ni tahlil qiladi. Rad etilsa <see cref="DlmsAssociationException"/>.</summary>
    public static AssociationInfo ParseAare(ReadOnlySpan<byte> apdu)
    {
        if (apdu.Length < 2 || apdu[0] != TagAare)
        {
            if (apdu.Length > 0 && apdu[0] == Xdlms.TagExceptionResponse) Xdlms.ThrowException(apdu);
            throw new DlmsFormatException($"AARE kutilgan edi, 0x{(apdu.Length > 0 ? apdu[0] : 0):X2} keldi.");
        }

        var ber = new BerReader(apdu);
        var content = ber.ReadTlv(out _);
        var inner = new BerReader(content);

        AssociationResult? result = null;
        byte diagnostic = 0;
        bool diagnosticFromProvider = false;
        ReadOnlySpan<byte> userInfo = default;

        while (!inner.End)
        {
            var value = inner.ReadTlv(out byte tag);
            switch (tag)
            {
                case 0xA2: // result [2] EXPLICIT INTEGER
                    result = (AssociationResult)LastByte(value);
                    break;
                case 0xA3: // result-source-diagnostic [3] EXPLICIT CHOICE
                    var diag = new BerReader(value);
                    var choice = diag.ReadTlv(out byte choiceTag);
                    diagnosticFromProvider = choiceTag == 0xA2;
                    diagnostic = LastByte(choice);
                    break;
                case 0xBE: // user-information [30] EXPLICIT OCTET STRING
                    var ui = new BerReader(value);
                    userInfo = ui.ReadTlv(out _);
                    break;
            }
        }

        if (result is null) throw new DlmsFormatException("AARE da result maydoni yo'q.");

        bool serviceError = !userInfo.IsEmpty && userInfo[0] == ConfirmedServiceErrorTag;
        if (result != AssociationResult.Accepted)
        {
            string reason = diagnosticFromProvider
                ? $"acse-service-provider={diagnostic}"
                : $"{(AcseServiceUserDiagnostic)diagnostic}";
            if (serviceError) reason += $", confirmed-service-error {Convert.ToHexString(userInfo)}";
            throw new DlmsAssociationException(result.Value, diagnostic,
                $"Assotsiatsiya rad etildi: {result}, sabab: {reason}.");
        }

        if (serviceError)
            throw new DlmsAssociationException(result.Value, diagnostic,
                $"Hisoblagich xDLMS InitiateRequest'ni rad etdi (confirmed-service-error {Convert.ToHexString(userInfo)}).");

        if (userInfo.IsEmpty || userInfo[0] != InitiateResponseTag)
            throw new DlmsFormatException("AARE da InitiateResponse yo'q.");
        return ParseInitiateResponse(userInfo);
    }

    private static AssociationInfo ParseInitiateResponse(ReadOnlySpan<byte> data)
    {
        int p = 1;
        if (data.Length < 2) throw new DlmsFormatException("InitiateResponse qisqa.");
        if (data[p++] != 0) p++; // negotiated-quality-of-service (ixtiyoriy)
        if (data.Length < p + 1 + 7 + 2) throw new DlmsFormatException("InitiateResponse qisqa.");
        byte version = data[p++];
        if (data[p] != 0x5F || data[p + 1] != 0x1F || data[p + 2] != 0x04)
            throw new DlmsFormatException("InitiateResponse: conformance maydoni topilmadi.");
        p += 4; // 5F 1F 04 00(unused bits)
        uint conformance = (uint)((data[p] << 16) | (data[p + 1] << 8) | data[p + 2]);
        p += 3;
        ushort maxPdu = (ushort)((data[p] << 8) | data[p + 1]);
        return new AssociationInfo((Conformance)conformance, maxPdu, version);
    }

    private static byte LastByte(ReadOnlySpan<byte> explicitInteger)
    {
        // EXPLICIT: ichida 02 01 xx
        var r = new BerReader(explicitInteger);
        var v = r.ReadTlv(out _);
        return v.IsEmpty ? (byte)0 : v[^1];
    }

    /// <summary>RLRQ (reason = normal).</summary>
    public static byte[] BuildRlrq() => [TagRlrq, 0x03, 0x80, 0x01, 0x00];

    public static bool IsRlre(ReadOnlySpan<byte> apdu) => apdu.Length > 0 && apdu[0] == TagRlre;

    /// <summary>Oddiy BER TLV o'quvchi (qisqa va uzun uzunlik shakllari).</summary>
    private ref struct BerReader(ReadOnlySpan<byte> data)
    {
        private readonly ReadOnlySpan<byte> _data = data;
        private int _p;

        public readonly bool End => _p >= _data.Length;

        public ReadOnlySpan<byte> ReadTlv(out byte tag)
        {
            if (_p + 2 > _data.Length) throw new DlmsFormatException("BER: kutilmagan oxir.");
            tag = _data[_p++];
            int length = _data[_p++];
            if (length > 0x80)
            {
                int n = length & 0x7F;
                if (n > 2 || _p + n > _data.Length) throw new DlmsFormatException("BER: noto'g'ri uzunlik.");
                length = 0;
                for (int i = 0; i < n; i++) length = (length << 8) | _data[_p++];
            }
            if (_p + length > _data.Length) throw new DlmsFormatException("BER: qiymat qisqa.");
            var value = _data.Slice(_p, length);
            _p += length;
            return value;
        }
    }
}
