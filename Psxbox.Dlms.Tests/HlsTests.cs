using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Cosem;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;
using static Psxbox.Dlms.Tests.Hex;

namespace Psxbox.Dlms.Tests;

public class HlsFunctionTests
{
    [Fact]
    public void Aes128_Fips197Vector()
        => Assert.Equal(B("69C4E0D86A7B0430D8CDB78070B4C55A"),
            Hls.Aes128(B("00112233445566778899AABBCCDDEEFF"), B("000102030405060708090A0B0C0D0E0F")));

    [Fact]
    public void Aes128_PadsShortChallenge()
    {
        var key = B("000102030405060708090A0B0C0D0E0F");
        Assert.Equal(Hls.Aes128(B("0102030405060708 0000000000000000"), key), Hls.Aes128(B("0102030405060708"), key));
        Assert.Equal(32, Hls.Aes128(new byte[17], key).Length);
    }

    [Fact]
    public void Aes128_WrongKeyLength_Throws()
        => Assert.Throws<ArgumentException>(() => Hls.Aes128(new byte[16], "00000000"u8));

    [Fact]
    public void Md5_And_Sha1_KnownValues()
    {
        // MD5("abc"), SHA-1("abc"): challenge "ab" ‖ secret "c"
        Assert.Equal(B("900150983CD24FB0D6963F7D28E17F72"), Hls.Md5("ab"u8, "c"u8));
        Assert.Equal(B("A9993E364706816ABA3E25717850C26C9CD0D89D"), Hls.Sha1("ab"u8, "c"u8));
    }

    [Fact]
    public void Sha256_ConcatenationOrder()
        // SHA-256("abc") = secret "a" ‖ title "b" ‖ title "" ‖ challenge "c" ‖ challenge ""
        => Assert.Equal(B("BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"),
            Hls.Sha256("a"u8, "b"u8, ""u8, "c"u8, ""u8));

    [Fact]
    public void Aarq_Hls_ContainsMechanismChallengeAndTitle()
    {
        var aarq = Acse.BuildAarq(DlmsAuthentication.HighSha256, B("1122334455667788"), Conformance.DefaultLn, 0xFFFF,
            B("4142434445464748"));
        Assert.Equal(B("""
            60 42 A1 09 06 07 60 85 74 05 08 01 01
            A6 0A 04 08 41 42 43 44 45 46 47 48
            8A 02 07 80 8B 07 60 85 74 05 08 02 06
            AC 0A 80 08 11 22 33 44 55 66 77 88
            BE 10 04 0E 01 00 00 00 06 5F 1F 04 00 00 7E 1F FF FF
            """), aarq);
    }

    [Fact]
    public void Aarq_MaxChallenge_LengthIsConsistent()
    {
        var aarq = Acse.BuildAarq(DlmsAuthentication.HighMd5, new byte[64], Conformance.DefaultLn, 0xFFFF, new byte[8]);
        Assert.Equal(0x60, aarq[0]);
        Assert.Equal(aarq.Length - 2, aarq[1]);
    }

    [Fact]
    public void Aare_Hls_ParsesChallengeTitleAndMechanism()
    {
        var info = Acse.ParseAare(B("""
            61 56 A1 09 06 07 60 85 74 05 08 01 01 A2 03 02 01 00 A3 05 A1 03 02 01 0E
            A4 0A 04 08 4D 4D 4D 00 00 00 00 01
            88 02 07 80 89 07 60 85 74 05 08 02 02
            AA 12 80 10 01 02 03 04 05 06 07 08 09 0A 0B 0C 0D 0E 0F 10
            BE 10 04 0E 08 00 06 5F 1F 04 00 00 1E 1D 04 C8 00 07
            """));
        Assert.Equal(B("0102030405060708090A0B0C0D0E0F10"), info.ServerChallenge);
        Assert.Equal(B("4D4D4D0000000001"), info.ServerSystemTitle);
        Assert.Equal(DlmsAuthentication.High, info.ServerMechanism);
    }
}

public class HlsClientTests
{
    // Sinov kalitlari: 0x00..0x0F va teskarisi (haqiqiy kalit emas)
    private static readonly byte[] Secret16 = Enumerable.Range(0, 16).Select(i => (byte)i).ToArray();
    private static readonly byte[] OtherSecret16 = Enumerable.Range(0, 16).Select(i => (byte)(0xFF - i)).ToArray();
    private static readonly byte[] ClientChallenge = B("A1A2A3A4A5A6A7A8A9AAABACADAEAFB0");
    private static readonly CosemAttribute Energy = new(CosemClass.Register, "1.0.1.8.0.255", 2);

    private static void UseKey(DlmsClientSettings settings, byte[] k) => settings.Password = k;

    private static (FakeMeter Meter, DlmsClient Client) Create(DlmsAuthentication mechanism, Action<FakeMeter>? meter = null,
        Action<DlmsClientSettings>? settings = null)
    {
        var m = new FakeMeter(48, HdlcServerAddress.FromLogicalPhysical(1, 12345))
        {
            HlsMechanism = mechanism,
            HlsSecret = Secret16,
        };
        m.Objects[Energy] = DlmsData.UInt32(42);
        meter?.Invoke(m);
        var s = DlmsClientSettings.ForHdlc(48, 1, 12345, mechanism);
        UseKey(s, Secret16);
        s.Hdlc.ResponseTimeoutMs = 300;
        s.ChallengeFactory = n => ClientChallenge[..n];
        settings?.Invoke(s);
        return (m, new DlmsClient(m, s));
    }

    [Theory]
    [InlineData(DlmsAuthentication.High)]
    [InlineData(DlmsAuthentication.HighMd5)]
    [InlineData(DlmsAuthentication.HighSha1)]
    public async Task Connect_And_Read(DlmsAuthentication mechanism)
    {
        var (meter, client) = Create(mechanism);
        await client.ConnectAsync();
        Assert.True(meter.Associated);
        Assert.Equal(ClientChallenge, meter.ReceivedClientChallenge);
        Assert.Equal(42u, (await client.GetAsync(Energy)).Value);
        // HLS javobi: Association LN, metod 1
        Assert.Contains(meter.ReceivedApdus, a => a[0] == 0xC3 && a[4] == 0x0F && a[11] == 0x01);
    }

    [Fact]
    public async Task Sha256_SendsAndUsesSystemTitles()
    {
        var clientTitle = B("4142434445464748");
        var (meter, client) = Create(DlmsAuthentication.HighSha256,
            m => m.ServerSystemTitle = B("4D4D4D0000000001"),
            s => s.ClientSystemTitle = clientTitle);
        await client.ConnectAsync();
        Assert.Equal(clientTitle, meter.ReceivedClientSystemTitle);
        Assert.True(meter.Associated);
    }

    [Fact]
    public async Task Sha256_WithoutClientTitle_Throws()
    {
        var (_, client) = Create(DlmsAuthentication.HighSha256, m => m.ServerSystemTitle = B("4D4D4D0000000001"));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task WrongSecret_ThrowsAuthentication()
    {
        var (meter, client) = Create(DlmsAuthentication.High, settings: s => UseKey(s, OtherSecret16));
        var ex = await Assert.ThrowsAsync<DlmsAuthenticationException>(() => client.ConnectAsync());
        Assert.Contains("ReadWriteDenied", ex.Message);
        Assert.False(client.IsConnected);
        Assert.False(meter.Associated);
    }

    [Fact]
    public async Task WrongServerResponse_IsRejected_UnlessVerificationDisabled()
    {
        var (_, client) = Create(DlmsAuthentication.HighMd5, m => m.HlsWrongServerResponse = true);
        await Assert.ThrowsAsync<DlmsAuthenticationException>(() => client.ConnectAsync());
        Assert.False(client.IsConnected);

        var (_, lenient) = Create(DlmsAuthentication.HighMd5, m => m.HlsWrongServerResponse = true,
            s => s.VerifyServerHlsResponse = false);
        await lenient.ConnectAsync();
        Assert.True(lenient.IsConnected);
    }

    [Fact]
    public async Task ManufacturerFunction_IsUsed()
    {
        static byte[] Xor(ReadOnlySpan<byte> challenge, ReadOnlySpan<byte> secret)
        {
            var r = challenge.ToArray();
            for (int i = 0; i < r.Length; i++) r[i] ^= secret[i % secret.Length];
            return r;
        }
        // Hisoblagich AES kutadi, mijoz XOR yuboradi → rad etiladi
        var (_, client) = Create(DlmsAuthentication.High, settings: s => s.ManufacturerHlsFunction = Xor);
        await Assert.ThrowsAsync<DlmsAuthenticationException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task MechanismMismatch_IsReportedInError()
    {
        var (_, client) = Create(DlmsAuthentication.High, m => m.AareMechanismOverride = DlmsAuthentication.HighGmac,
            s => UseKey(s, OtherSecret16));
        var ex = await Assert.ThrowsAsync<DlmsAuthenticationException>(() => client.ConnectAsync());
        Assert.Contains("HighGmac", ex.Message);
    }

    [Theory]
    [InlineData(DlmsAuthentication.HighGmac)]
    [InlineData(DlmsAuthentication.HighEcdsa)]
    public async Task UnsupportedMechanisms_Throw(DlmsAuthentication mechanism)
    {
        var (_, client) = Create(DlmsAuthentication.High, settings: s => s.Authentication = mechanism);
        await Assert.ThrowsAsync<NotSupportedException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task MeterRejectsMechanism_InAare()
    {
        var (_, client) = Create(DlmsAuthentication.HighSha1, m => m.HlsMechanism = DlmsAuthentication.HighMd5);
        var ex = await Assert.ThrowsAsync<DlmsAssociationException>(() => client.ConnectAsync());
        Assert.Equal((byte)AcseServiceUserDiagnostic.AuthenticationMechanismNameNotRecognised, ex.Diagnostic);
    }
}
