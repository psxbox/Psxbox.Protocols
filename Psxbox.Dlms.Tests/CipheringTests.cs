using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Cosem;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;
using static Psxbox.Dlms.Tests.Hex;

namespace Psxbox.Dlms.Tests;

/// <summary>Sinov kalitlari bayt ketma-ketligidan yasaladi (haqiqiy kalitlar emas).</summary>
internal static class TestKeys
{
    public static byte[] Seq(int start, int length = 16) => Enumerable.Range(start, length).Select(i => (byte)i).ToArray();
    public static readonly byte[] Ek = Seq(0x00);
    public static readonly byte[] Ak = Seq(0xD0);
    public static readonly byte[] ClientTitle = B("4D4D4D0000000001");
    public static readonly byte[] ServerTitle = B("4D4D4D0000BC614E");
}

public class GloCipherTests
{
    private static readonly byte[] Get = B("C0 01 C1 00 03 01 00 01 08 00 FF 02 00");

    [Theory]
    [InlineData(SecurityPolicy.AuthenticatedEncrypted)]
    [InlineData(SecurityPolicy.Authenticated)]
    [InlineData(SecurityPolicy.Encrypted)]
    public void RoundTrip(SecurityPolicy policy)
    {
        var glo = GloCipher.Protect(Get, policy, 0x01234567, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        Assert.Equal(0xC8, glo[0]);
        Assert.Equal(glo.Length - 2, glo[1]);
        Assert.Equal((byte)policy, glo[2]);
        Assert.Equal(B("01234567"), glo[3..7]);
        int expectedLength = 2 + 5 + Get.Length + (policy == SecurityPolicy.Encrypted ? 0 : GloCipher.TagLength);
        Assert.Equal(expectedLength, glo.Length);
        if (policy == SecurityPolicy.Authenticated) Assert.Equal(Get, glo[7..(7 + Get.Length)]);
        else Assert.NotEqual(Get, glo[7..(7 + Get.Length)]);

        var (apdu, p, ic) = GloCipher.Unprotect(glo, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        Assert.Equal(Get, apdu);
        Assert.Equal(policy, p);
        Assert.Equal(0x01234567u, ic);
    }

    [Fact]
    public void EncryptedOnly_MatchesGcmCiphertext()
    {
        // Faqat shifrlash GCM ning shifr qismi bilan bir xil bo'lishi kerak (teg tashlanadi)
        var full = GloCipher.Protect(Get, SecurityPolicy.AuthenticatedEncrypted, 7, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        var encOnly = GloCipher.Protect(Get, SecurityPolicy.Encrypted, 7, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        Assert.Equal(full[7..(7 + Get.Length)], encOnly[7..]);
    }

    [Fact]
    public void Tampered_Throws()
    {
        var glo = GloCipher.Protect(Get, SecurityPolicy.AuthenticatedEncrypted, 1, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        glo[10] ^= 0x01;
        Assert.Throws<DlmsCipheringException>(() => GloCipher.Unprotect(glo, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak));
    }

    [Fact]
    public void WrongTitleOrKey_Throws()
    {
        var glo = GloCipher.Protect(Get, SecurityPolicy.Authenticated, 1, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        Assert.Throws<DlmsCipheringException>(() => GloCipher.Unprotect(glo, TestKeys.ServerTitle, TestKeys.Ek, TestKeys.Ak));
        Assert.Throws<DlmsCipheringException>(() => GloCipher.Unprotect(glo, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Seq(0x40)));
    }

    [Theory]
    [InlineData(0xC0, 0xC8)]
    [InlineData(0xC3, 0xCB)]
    [InlineData(0xC4, 0xCC)]
    [InlineData(0xC7, 0xCF)]
    [InlineData(0x01, 0x21)]
    [InlineData(0x08, 0x28)]
    public void GloTags(byte plain, byte glo) => Assert.Equal(glo, GloCipher.ToGloTag(plain));

    [Fact]
    public void HlsGmac_Layout()
    {
        var v = GloCipher.HlsGmac(B("0102030405060708"), 0x10, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak);
        Assert.Equal(17, v.Length);
        Assert.Equal(0x10, v[0]);
        Assert.Equal(B("00000010"), v[1..5]);
        // Boshqa IC yoki challenge boshqa teg beradi
        Assert.NotEqual(v, GloCipher.HlsGmac(B("0102030405060708"), 0x11, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak));
        Assert.NotEqual(v[5..], GloCipher.HlsGmac(B("0102030405060709"), 0x10, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak)[5..]);
    }

    [Fact]
    public void Aarq_Ciphered_UsesContext3AndGloInitiate()
    {
        var aarq = Acse.BuildAarq(DlmsAuthentication.HighGmac, B("0102030405060708"), Conformance.DefaultLn, 0xFFFF,
            TestKeys.ClientTitle, apdu => GloCipher.Protect(apdu, SecurityPolicy.AuthenticatedEncrypted, 1, TestKeys.ClientTitle, TestKeys.Ek, TestKeys.Ak));
        Assert.Equal(B("A1 09 06 07 60 85 74 05 08 01 03"), aarq[2..13]);
        int be = Array.IndexOf(aarq, (byte)0xBE);
        Assert.Equal(0x04, aarq[be + 2]);
        Assert.Equal(0x21, aarq[be + 4]); // glo-initiateRequest
        Assert.Contains((byte)0x05, aarq[(Array.IndexOf(aarq, (byte)0x8B) + 2)..(Array.IndexOf(aarq, (byte)0x8B) + 9)]);
    }
}

public class CipheredClientTests
{
    private static readonly ObisCode EnergyObis = "1.0.1.8.0.255";
    private static readonly CosemAttribute Energy = new(CosemClass.Register, EnergyObis, 2);
    private static readonly CosemAttribute EnergyScaler = new(CosemClass.Register, EnergyObis, 3);

    private static (FakeMeter Meter, DlmsClient Client, DlmsSecuritySettings Security) Create(
        DlmsAuthentication authentication = DlmsAuthentication.HighGmac,
        Action<FakeMeter>? meter = null, Action<DlmsClientSettings, DlmsSecuritySettings>? settings = null)
    {
        var m = new FakeMeter(48, HdlcServerAddress.FromLogicalPhysical(1, 12345))
        {
            BlockCipherKey = TestKeys.Ek,
            AuthenticationKey = TestKeys.Ak,
            ServerSystemTitle = TestKeys.ServerTitle,
            LastClientInvocationCounter = 500,
        };
        m.Objects[Energy] = DlmsData.UInt32(123456);
        m.Objects[EnergyScaler] = DlmsData.Structure(DlmsData.Int8(-2), DlmsData.Enum(30));
        m.Objects[FakeMeter.InvocationCounterAttribute] = DlmsData.UInt32(500);
        meter?.Invoke(m);

        var security = new DlmsSecuritySettings { BlockCipherKey = TestKeys.Ek, AuthenticationKey = TestKeys.Ak };
        var s = DlmsClientSettings.ForHdlc(48, 1, 12345, authentication);
        s.ClientSystemTitle = TestKeys.ClientTitle;
        s.Security = security;
        s.Hdlc.ResponseTimeoutMs = 300;
        settings?.Invoke(s, security);
        return (m, new DlmsClient(m, s), security);
    }

    [Fact]
    public async Task HlsGmac_ReadsInvocationCounter_AndReadsRegisterEncrypted()
    {
        var (meter, client, security) = Create();
        await client.ConnectAsync();

        Assert.True(meter.Associated);
        Assert.True(meter.CipheredAssociation);
        Assert.Equal(TestKeys.ClientTitle, meter.ReceivedClientSystemTitle);
        // Public client (16) orqali IC o'qildi: 500 → mijoz 501 dan boshlaydi
        Assert.Contains(meter.ReceivedFrames, f => f.Kind == HdlcFrameKind.Snrm && f.Source[0] == 0x21);

        var value = await client.ReadRegisterAsync(EnergyObis);
        Assert.Equal(1234.56, value.Value!.Value, 6);

        // Kanal orqali faqat glo-APDU lar ketdi (AARQ dan keyin)
        var afterAarq = meter.ReceivedApdus.SkipWhile(a => a[0] != 0x60 || a[12] != 0x03).Skip(1).ToList();
        Assert.NotEmpty(afterAarq);
        Assert.All(afterAarq, a => Assert.InRange(a[0], 0xC8, 0xCF));
        Assert.Contains(meter.ReceivedPlainApdus, a => a[0] == 0xC0);
        Assert.True(security.InvocationCounter > 501);
        Assert.Equal(security.InvocationCounter - 1, meter.LastClientInvocationCounter);
    }

    [Fact]
    public async Task ExplicitInvocationCounter_WithoutReading()
    {
        var (meter, client, security) = Create(settings: (_, sec) => { sec.ReadInvocationCounter = false; sec.InvocationCounter = 9000; });
        await client.ConnectAsync();
        Assert.DoesNotContain(meter.ReceivedFrames, f => f.Source[0] == 0x21);
        Assert.Equal(123456u, (await client.GetAsync(Energy)).Value);
        Assert.True(meter.LastClientInvocationCounter >= 9000);
    }

    [Fact]
    public async Task AuthenticatedOnlyPolicy()
    {
        var (meter, client, _) = Create(meter: m => m.ServerPolicy = 0x10,
            settings: (_, sec) => sec.Policy = SecurityPolicy.Authenticated);
        await client.ConnectAsync();
        Assert.Equal(123456u, (await client.GetAsync(Energy)).Value);
        Assert.Contains(meter.ReceivedApdus, a => a[0] == 0xC8 && a[2] == 0x10);
    }

    [Fact]
    public async Task LowAuthentication_WithCiphering()
    {
        var (meter, client, _) = Create(DlmsAuthentication.Low, settings: (s, _) => s.Password = TestKeys.Seq(0x30, 8));
        await client.ConnectAsync();
        Assert.True(meter.CipheredAssociation);
        Assert.Equal(123456u, (await client.GetAsync(Energy)).Value);
    }

    [Fact]
    public async Task BlockTransfer_Ciphered()
    {
        var big = DlmsData.Array(Enumerable.Range(0, 200).Select(i => DlmsData.UInt32((uint)i)));
        var attr = new CosemAttribute(CosemClass.Data, "0.0.96.1.0.255", 2);
        var (_, client, _) = Create(meter: m => { m.Objects[attr] = big; m.BlockSize = 150; m.MaxInfoTransmit = 64; });
        await client.ConnectAsync();
        Assert.Equal(big, await client.GetAsync(attr));
    }

    [Fact]
    public async Task WrongKey_RejectedInAare()
    {
        var (_, client, _) = Create(settings: (_, sec) => sec.AuthenticationKey = TestKeys.Seq(0x40));
        var ex = await Assert.ThrowsAsync<DlmsAssociationException>(() => client.ConnectAsync());
        Assert.Equal((byte)AcseServiceUserDiagnostic.AuthenticationFailure, ex.Diagnostic);
    }

    [Fact]
    public async Task TamperedResponse_Throws()
    {
        var (meter, client, _) = Create();
        await client.ConnectAsync();
        meter.CorruptNextResponse = true;
        await Assert.ThrowsAsync<DlmsCipheringException>(() => client.GetAsync(Energy));
    }

    [Fact]
    public async Task ReplayedServerCounter_Throws()
    {
        var (meter, client, _) = Create();
        await client.ConnectAsync();
        await client.GetAsync(Energy);
        meter.ReplayServerCounter = true;
        await Assert.ThrowsAsync<DlmsCipheringException>(() => client.GetAsync(Energy));
    }

    [Fact]
    public async Task WrongServerGmac_FailsAuthentication()
    {
        var (_, client, _) = Create(meter: m => m.HlsWrongServerResponse = true);
        await Assert.ThrowsAsync<DlmsAuthenticationException>(() => client.ConnectAsync());
        Assert.False(client.IsConnected);
    }

    [Fact]
    public async Task MissingSystemTitle_Throws()
    {
        var (_, client, _) = Create(settings: (s, _) => s.ClientSystemTitle = null);
        await Assert.ThrowsAsync<ArgumentException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task InvalidKeyLength_Throws()
    {
        var (_, client, _) = Create(settings: (_, sec) => sec.BlockCipherKey = TestKeys.Seq(0, 8));
        await Assert.ThrowsAsync<ArgumentException>(() => client.ConnectAsync());
    }

    [Fact]
    public async Task HighGmac_WithoutSecurity_NotSupported()
    {
        var (_, client, _) = Create(settings: (s, _) => s.Security = null);
        await Assert.ThrowsAsync<NotSupportedException>(() => client.ConnectAsync());
    }
}
