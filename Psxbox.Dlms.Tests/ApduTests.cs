using System.Text;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Cosem;
using Psxbox.Dlms.Data;
using static Psxbox.Dlms.Tests.Hex;

namespace Psxbox.Dlms.Tests;

public class AcseTests
{
    [Fact]
    public void Aarq_LowLevelSecurity()
    {
        var aarq = Acse.BuildAarq(DlmsAuthentication.Low, Encoding.ASCII.GetBytes("12345678"), Conformance.DefaultLn, 0x04B0);
        Assert.Equal(B("""
            60 36 A1 09 06 07 60 85 74 05 08 01 01
            8A 02 07 80 8B 07 60 85 74 05 08 02 01
            AC 0A 80 08 31 32 33 34 35 36 37 38
            BE 10 04 0E 01 00 00 00 06 5F 1F 04 00 00 7E 1F 04 B0
            """), aarq);
    }

    [Fact]
    public void Aarq_NoAuthentication()
    {
        var aarq = Acse.BuildAarq(DlmsAuthentication.None, [], Conformance.DefaultLn, 0xFFFF);
        Assert.Equal(B("60 1D A1 09 06 07 60 85 74 05 08 01 01 BE 10 04 0E 01 00 00 00 06 5F 1F 04 00 00 7E 1F FF FF"), aarq);
    }

    [Fact]
    public void Conformance_DefaultBits() => Assert.Equal(0x007E1Fu, (uint)Conformance.DefaultLn);

    [Fact]
    public void Aare_Accepted()
    {
        var info = Acse.ParseAare(B("""
            61 29 A1 09 06 07 60 85 74 05 08 01 01 A2 03 02 01 00 A3 05 A1 03 02 01 00
            BE 10 04 0E 08 00 06 5F 1F 04 00 00 1E 1D 04 C8 00 07
            """));
        Assert.Equal(0x001E1Du, (uint)info.NegotiatedConformance);
        Assert.Equal(0x04C8, info.ServerMaxReceivePduSize);
        Assert.Equal(6, info.DlmsVersion);
        Assert.True(info.NegotiatedConformance.HasFlag(Conformance.MultipleReferences));
        Assert.False(info.NegotiatedConformance.HasFlag(Conformance.EventNotification));
    }

    [Fact]
    public void Aare_AuthenticationFailure()
    {
        var ex = Assert.Throws<DlmsAssociationException>(() => Acse.ParseAare(B(
            "61 1F A1 09 06 07 60 85 74 05 08 01 01 A2 03 02 01 01 A3 05 A1 03 02 01 0D BE 06 04 04 0E 01 06 00")));
        Assert.Equal(AssociationResult.RejectedPermanent, ex.Result);
        Assert.Equal((byte)AcseServiceUserDiagnostic.AuthenticationFailure, ex.Diagnostic);
        Assert.Contains("AuthenticationFailure", ex.Message);
    }

    [Fact]
    public void Aare_NotAare_Throws()
        => Assert.Throws<DlmsFormatException>(() => Acse.ParseAare(B("C4 01 C1 00 11 00")));
}

public class XdlmsTests
{
    private static readonly CosemAttribute Energy = new(CosemClass.Register, "1.0.1.8.0.255", 2);

    [Fact]
    public void GetRequestNormal()
        => Assert.Equal(B("C0 01 C1 00 03 01 00 01 08 00 FF 02 00"), Xdlms.GetNormal(0xC1, Energy, null));

    [Fact]
    public void GetRequestNext()
        => Assert.Equal(B("C0 02 C1 00 00 00 05"), Xdlms.GetNext(0xC1, 5));

    [Fact]
    public void GetRequestWithList()
        => Assert.Equal(B("C0 03 C2 02 00 03 01 00 01 08 00 FF 02 00 00 03 01 00 01 08 00 FF 03 00"),
            Xdlms.GetWithList(0xC2, [(Energy, null), (Energy with { AttributeId = 3 }, null)]));

    [Fact]
    public void GetRequest_RangeDescriptor()
    {
        var from = DlmsDateTime.FromDateTimeOffset(new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(5)));
        var to = DlmsDateTime.FromDateTimeOffset(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(5)));
        var request = Xdlms.GetNormal(0xC1, new CosemAttribute(CosemClass.ProfileGeneric, "1.0.99.1.0.255", 2),
            CosemExtensions.RangeDescriptor(from, to));
        Assert.Equal(B("""
            C0 01 C1 00 07 01 00 63 01 00 FF 02 01 01
            02 04
              02 04 12 00 08 09 06 00 00 01 00 00 FF 0F 02 12 00 00
              09 0C 07 EA 0C 01 FF 00 00 00 00 FE D4 00
              09 0C 07 EA 0C 02 FF 00 00 00 00 FE D4 00
              01 00
            """), request);
    }

    [Fact]
    public void GetResponseNormal_Data()
    {
        var r = Xdlms.ParseGetResponse(B("C4 01 C1 00 06 00 00 30 39"));
        Assert.Equal(GetResponseKind.Normal, r.Kind);
        Assert.Equal(12345u, r.Result.GetValueOrThrow().Value);
    }

    [Fact]
    public void GetResponseNormal_AccessError()
    {
        var r = Xdlms.ParseGetResponse(B("C4 01 C1 01 04"));
        Assert.Equal(DataAccessResult.ObjectUndefined, r.Result.Result);
        Assert.Throws<DlmsAccessException>(() => r.Result.GetValueOrThrow());
    }

    [Fact]
    public void GetResponseWithList()
    {
        var r = Xdlms.ParseGetResponse(B("C4 03 C1 02 00 06 00 00 00 01 01 03"));
        Assert.Equal(2, r.Results.Count);
        Assert.True(r.Results[0].IsSuccess);
        Assert.Equal(DataAccessResult.ReadWriteDenied, r.Results[1].Result);
    }

    [Fact]
    public void GetResponseWithDataBlock()
    {
        var r = Xdlms.ParseGetResponse(B("C4 02 C1 00 00 00 00 01 00 03 01 02 02"));
        Assert.False(r.LastBlock);
        Assert.Equal(1u, r.BlockNumber);
        Assert.Equal(B("01 02 02"), r.RawData);
    }

    [Fact]
    public void ExceptionResponse_Throws()
    {
        var ex = Assert.Throws<DlmsServiceException>(() => Xdlms.ParseGetResponse(B("D8 01 02")));
        Assert.Contains("service-not-allowed", ex.Message);
    }

    [Fact]
    public void ActionRequestAndResponse()
    {
        Assert.Equal(B("C3 01 C1 00 46 00 00 60 03 0A FF 01 01 0F 00"),
            Xdlms.ActionNormal(0xC1, new CosemMethod(CosemClass.DisconnectControl, "0.0.96.3.10.255", 1), DlmsData.Int8(0)));
        var (iid, result, ret) = Xdlms.ParseActionResponse(B("C7 01 C1 00 00"));
        Assert.Equal(0xC1, iid);
        Assert.Equal(ActionResult.Success, result);
        Assert.Null(ret);
    }
}
