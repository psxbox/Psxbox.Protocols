using System.Text;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Data;
using Psxbox.Dlms.Hdlc;

namespace Psxbox.Dlms;

/// <summary>DLMS mijoz sozlamalari.</summary>
public sealed class DlmsClientSettings
{
    /// <summary>HDLC kanal sozlamalari (manzillar, kadr o'lchami, timeout).</summary>
    public HdlcSettings Hdlc { get; set; } = new();

    public DlmsAuthentication Authentication { get; set; } = DlmsAuthentication.None;

    /// <summary>LLS paroli (baytlar).</summary>
    public byte[] Password { get; set; } = [];

    /// <summary>LLS parolini ASCII matn sifatida o'rnatish.</summary>
    public string PasswordText { set => Password = Encoding.ASCII.GetBytes(value ?? ""); }

    /// <summary>AARQ da taklif qilinadigan conformance.</summary>
    public Conformance ProposedConformance { get; set; } = Conformance.DefaultLn;

    /// <summary>Mijoz qabul qila oladigan maksimal APDU (client-max-receive-pdu-size).</summary>
    public ushort MaxReceivePduSize { get; set; } = 0xFFFF;

    /// <summary>Javob kelmaganda kadrni qayta yuborish soni.</summary>
    public int RetryCount { get; set; } = 2;

    /// <summary>GET-with-list so'rovidagi maksimal atributlar soni; ko'p bo'lsa bo'lib yuboriladi.</summary>
    public int MaxListCount { get; set; } = 10;

    /// <summary>Sana-vaqt deviation ishorasi (hisoblagichga qarab).</summary>
    public DeviationMode DeviationMode { get; set; } = DeviationMode.UtcMinusLocal;

    /// <summary>
    /// Profil oralig'i (range_descriptor) sanalariga deviation yozish. false bo'lsa 0x8000
    /// ("ko'rsatilmagan") yoziladi va vaqt hisoblagichning mahalliy vaqti deb tushuniladi.
    /// </summary>
    public bool RangeIncludesDeviation { get; set; } = true;

    /// <summary>Uzishdan oldin RLRQ (release request) yuborish.</summary>
    public bool SendReleaseRequest { get; set; }

    /// <summary>
    /// MyGateway DLMS qurilma sozlamalaridan (ClientAddress, LogicalAddress, PhysicalAddress) HDLC manzillari.
    /// </summary>
    public static DlmsClientSettings ForHdlc(int clientAddress, int logicalAddress, int physicalAddress,
        DlmsAuthentication authentication = DlmsAuthentication.None, string? password = null) => new()
    {
        Hdlc = new HdlcSettings
        {
            ClientAddress = clientAddress,
            ServerAddress = HdlcServerAddress.FromLogicalPhysical(logicalAddress, physicalAddress),
        },
        Authentication = authentication,
        Password = Encoding.ASCII.GetBytes(password ?? ""),
    };
}
