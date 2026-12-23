using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Cosem;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;

namespace Psxbox.Dlms.Tests;

public class DlmsClientTests
{
    private static readonly ObisCode EnergyObis = "1.0.1.8.0.255";
    private static readonly CosemAttribute EnergyValue = new(CosemClass.Register, EnergyObis, 2);
    private static readonly CosemAttribute EnergyScaler = new(CosemClass.Register, EnergyObis, 3);
    private static readonly HdlcServerAddress Server = HdlcServerAddress.FromLogicalPhysical(1, 12345);

    private static (FakeMeter Meter, DlmsClient Client) Create(Action<FakeMeter>? configure = null,
        Action<DlmsClientSettings>? settings = null)
    {
        var meter = new FakeMeter(17, Server) { Password = "00000000"u8.ToArray() };
        meter.Objects[EnergyValue] = DlmsData.UInt32(123456);
        meter.Objects[EnergyScaler] = DlmsData.Structure(DlmsData.Int8(-2), DlmsData.Enum(30));
        configure?.Invoke(meter);
        var s = DlmsClientSettings.ForHdlc(17, 1, 12345, DlmsAuthentication.Low, "00000000");
        s.Hdlc.ResponseTimeoutMs = 300;
        settings?.Invoke(s);
        return (meter, new DlmsClient(meter, s));
    }

    [Fact]
    public async Task Connect_ReadRegister_Disconnect()
    {
        var (meter, client) = Create();
        await client.ConnectAsync();
        Assert.True(meter.Associated);
        Assert.NotNull(client.Association);

        var value = await client.ReadRegisterAsync(EnergyObis);
        Assert.Equal(123456u, value.Raw.Value);
        Assert.Equal(-2, value.Scaler);
        Assert.Equal(30, value.Unit);
        Assert.Equal(1234.56, value.Value!.Value, 6);

        // ikkala atribut bitta GET-with-list bilan
        Assert.Equal(0xC0, meter.ReceivedApdus[^1][0]);
        Assert.Equal(0x03, meter.ReceivedApdus[^1][1]);

        await client.DisconnectAsync();
        Assert.False(meter.HdlcConnected);
        Assert.False(client.IsConnected);
        Assert.Equal(HdlcFrameKind.Disc, meter.ReceivedFrames[^1].Kind);
    }

    [Fact]
    public async Task FramesUseFourByteServerAddressAndClient17()
    {
        var (meter, client) = Create();
        await client.ConnectAsync();
        var snrm = meter.ReceivedFrames[0];
        Assert.Equal(HdlcFrameKind.Snrm, snrm.Kind);
        Assert.Equal(new byte[] { 0x00, 0x02, 0xC0, 0x73 }, snrm.Destination);
        Assert.Equal(new byte[] { 0x23 }, snrm.Source);
        Assert.Empty(snrm.Information); // standart parametrlar — bo'sh SNRM
    }

    [Fact]
    public async Task WrongPassword_ThrowsAssociationException()
    {
        var (_, client) = Create(m => m.Password = "11111111"u8.ToArray());
        var ex = await Assert.ThrowsAsync<DlmsAssociationException>(() => client.ConnectAsync());
        Assert.Equal((byte)AcseServiceUserDiagnostic.AuthenticationFailure, ex.Diagnostic);
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task Get_BeforeConnect_Throws()
    {
        var (_, client) = Create();
        await Assert.ThrowsAsync<DlmsException>(() => client.GetAsync(EnergyValue));
    }

    [Fact]
    public async Task Get_AccessError_ThrowsWithResult()
    {
        var (_, client) = Create(m => m.Errors[EnergyValue] = DataAccessResult.ReadWriteDenied);
        await client.ConnectAsync();
        var ex = await Assert.ThrowsAsync<DlmsAccessException>(() => client.GetAsync(EnergyValue));
        Assert.Equal(DataAccessResult.ReadWriteDenied, ex.Result);

        var result = await client.GetResultAsync(EnergyValue);
        Assert.False(result.IsSuccess);
    }

    [Fact]
    public async Task Get_BlockTransfer_And_HdlcSegmentation()
    {
        var big = DlmsData.Array(Enumerable.Range(0, 300).Select(i => DlmsData.UInt32((uint)i)));
        var attr = new CosemAttribute(CosemClass.Data, "0.0.96.1.0.255", 2);
        var (meter, client) = Create(m =>
        {
            m.Objects[attr] = big;
            m.BlockSize = 200;        // xDLMS bloklari
            m.MaxInfoTransmit = 64;   // har blok bir nechta HDLC segmentda
        });
        await client.ConnectAsync();
        var value = await client.GetAsync(attr);
        Assert.Equal(big, value);
        Assert.Contains(meter.ReceivedApdus, a => a[0] == 0xC0 && a[1] == 0x02); // GET-Request-Next
        Assert.Contains(meter.ReceivedFrames, f => f.Kind == HdlcFrameKind.ReceiveReady);
    }

    [Fact]
    public async Task GetList_BlockTransfer()
    {
        var attrs = Enumerable.Range(1, 8).Select(i => new CosemAttribute(CosemClass.Data, new ObisCode(0, 0, 96, 1, (byte)i, 255), 2)).ToList();
        var (_, client) = Create(m =>
        {
            foreach (var a in attrs) m.Objects[a] = DlmsData.VisibleString(new string('x', 20) + a.LogicalName.E);
            m.BlockSize = 50;
        });
        await client.ConnectAsync();
        var results = await client.GetListAsync(attrs);
        Assert.Equal(8, results.Count);
        Assert.Equal(new string('x', 20) + "8", results[7].Value!.Value);
    }

    [Fact]
    public async Task GetList_FallsBackToSingleGets_WhenNoMultipleReferences()
    {
        var (meter, client) = Create(m => m.Conformance = Conformance.Get | Conformance.SelectiveAccess | Conformance.BlockTransferWithGetOrRead);
        await client.ConnectAsync();
        var value = await client.ReadRegisterAsync(EnergyObis);
        Assert.Equal(1234.56, value.Value!.Value, 6);
        Assert.DoesNotContain(meter.ReceivedApdus, a => a[0] == 0xC0 && a[1] == 0x03);
    }

    [Fact]
    public async Task GetList_SplitsByMaxListCount()
    {
        var attrs = Enumerable.Range(1, 5).Select(i => new CosemAttribute(CosemClass.Data, new ObisCode(0, 0, 96, 1, (byte)i, 255), 2)).ToList();
        var (meter, client) = Create(m => { foreach (var a in attrs) m.Objects[a] = DlmsData.UInt8(a.LogicalName.E); },
            s => s.MaxListCount = 2);
        await client.ConnectAsync();
        var results = await client.GetListAsync(attrs);
        Assert.Equal([1, 2, 3, 4, 5], results.Select(r => (int)r.Value!.ToInt64()));
        Assert.Equal(3, meter.ReceivedApdus.Count(a => a[0] == 0xC0 && a[1] == 0x03));
    }

    [Fact]
    public async Task ReadProfileByRange_SendsRangeDescriptor_AndSplitsLongRequest()
    {
        var profile = new ObisCode(1, 0, 99, 1, 0, 255);
        SelectiveAccess? received = null;
        var (meter, client) = Create(m =>
        {
            m.MaxInfoReceive = 32; // so'rov HDLC segmentlariga bo'linadi
            m.SelectiveHandler = (a, access) =>
            {
                received = access;
                return DlmsData.Array(
                    DlmsData.Structure(DlmsData.OctetString(DlmsDateTime.FromDateTimeOffset(new DateTimeOffset(2026, 12, 1, 0, 30, 0, TimeSpan.FromHours(5))).ToBytes()), DlmsData.UInt32(10)),
                    DlmsData.Structure(DlmsData.OctetString(DlmsDateTime.FromDateTimeOffset(new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.FromHours(5))).ToBytes()), DlmsData.UInt32(20)));
            };
        });
        await client.ConnectAsync();
        var from = new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.FromHours(5));
        var rows = await client.ReadProfileByRangeAsync(profile, from, from.AddDays(1));

        Assert.Equal(2, rows.Count);
        Assert.Equal(20u, rows[1][1].Value);
        Assert.Equal(new DateTimeOffset(2026, 12, 1, 1, 0, 0, TimeSpan.FromHours(5)), rows[1][0].ToDateTime().ToDateTimeOffset());

        Assert.NotNull(received);
        Assert.Equal(1, received!.Selector);
        var p = received.Parameters.Items;
        Assert.Equal(CosemExtensions.ClockObis, p[0].Items[1].ToObisCode());
        Assert.Equal(from, p[1].ToDateTime().ToDateTimeOffset());
        Assert.Equal(from.AddDays(1), p[2].ToDateTime().ToDateTimeOffset());
        Assert.Contains(meter.ReceivedFrames, f => f.Kind == HdlcFrameKind.Information && f.Segmented);
    }

    [Fact]
    public async Task ReadCaptureObjects()
    {
        var profile = new ObisCode(1, 0, 99, 1, 0, 255);
        var (_, client) = Create(m => m.Objects[new CosemAttribute(CosemClass.ProfileGeneric, profile, 3)] = DlmsData.Array(
            CosemExtensions.ClockColumn.ToData(),
            new CaptureObject(CosemClass.Register, EnergyObis, 2, 0).ToData()));
        await client.ConnectAsync();
        var columns = await client.ReadCaptureObjectsAsync(profile);
        Assert.Equal(2, columns.Count);
        Assert.Equal(EnergyValue, columns[1].Attribute);
    }

    [Fact]
    public async Task ReadClock()
    {
        var now = new DateTimeOffset(2026, 12, 23, 20, 41, 5, TimeSpan.FromHours(5));
        var (_, client) = Create(m => m.Objects[new CosemAttribute(CosemClass.Clock, CosemExtensions.ClockObis, 2)]
            = DlmsData.OctetString(DlmsDateTime.FromDateTimeOffset(now).ToBytes()));
        await client.ConnectAsync();
        var clock = await client.ReadClockAsync();
        Assert.Equal(now, clock.ToDateTimeOffset());
    }

    [Fact]
    public async Task Action_RemoteDisconnect()
    {
        var relay = new ObisCode(0, 0, 96, 3, 10, 255);
        CosemMethod? called = null;
        var (_, client) = Create(m => m.ActionHandler = (method, param) =>
        {
            called = method;
            return method.MethodId == 1 ? ActionResult.Success : ActionResult.ReadWriteDenied;
        });
        await client.ConnectAsync();
        await client.RemoteDisconnectAsync(relay);
        Assert.Equal(new CosemMethod(CosemClass.DisconnectControl, relay, 1), called);

        var ex = await Assert.ThrowsAsync<DlmsActionException>(() => client.RemoteReconnectAsync(relay));
        Assert.Equal(ActionResult.ReadWriteDenied, ex.Result);
    }

    [Fact]
    public async Task Retry_WhenFrameDropped()
    {
        var (meter, client) = Create();
        await client.ConnectAsync();
        meter.DropNextFrames = 1;
        var value = await client.GetAsync(EnergyValue);
        Assert.Equal(123456u, value.Value);
    }

    [Fact]
    public async Task NoResponse_ThrowsTimeout()
    {
        var (meter, client) = Create(settings: s => s.RetryCount = 1);
        meter.DropNextFrames = 2;
        await Assert.ThrowsAsync<TimeoutException>(() => client.ConnectAsync());
        Assert.Equal(2, meter.ReceivedFrames.Count(f => f.Kind == HdlcFrameKind.Snrm));
    }

    [Fact]
    public async Task IgnoresNoiseAndFramesForOtherClients()
    {
        var (meter, client) = Create(m => m.Noise = [0x00, 0xFF, 0x7E, 0x7E, 0x12]);
        await client.ConnectAsync();
        // boshqa mijozga (client 16) kadr
        meter.Inject(new HdlcFrame { Destination = [0x21], Source = [0x03], Control = HdlcFrame.UaControl }.Encode());
        var value = await client.GetAsync(EnergyValue);
        Assert.Equal(123456u, value.Value);
    }

    [Fact]
    public async Task Cancellation_IsNotReportedAsTimeout()
    {
        var (meter, client) = Create(settings: s => s.Hdlc.ResponseTimeoutMs = 5000);
        await client.ConnectAsync();
        meter.DropNextFrames = 10;
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.GetAsync(EnergyValue, cts.Token));
    }

    [Fact]
    public async Task Dispose_SendsDisc()
    {
        var (meter, client) = Create();
        await client.ConnectAsync();
        await client.DisposeAsync();
        Assert.False(meter.HdlcConnected);
    }
}
