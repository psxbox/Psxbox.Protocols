namespace Psxbox.Dlms.Hdlc;

/// <summary>HDLC kanal sozlamalari.</summary>
public sealed class HdlcSettings
{
    /// <summary>Mijoz manzili (SAP): 16 — public client, 17 — management va h.k. 1 bayt sifatida kodlanadi.</summary>
    public int ClientAddress { get; set; } = 16;

    /// <summary>Hisoblagich manzili.</summary>
    public HdlcServerAddress ServerAddress { get; set; } = new(1, 0, 1);

    /// <summary>Taklif qilinadigan maksimal yuborish ma'lumot maydoni (bayt).</summary>
    public int MaxInfoTransmit { get; set; } = 128;

    /// <summary>Taklif qilinadigan maksimal qabul ma'lumot maydoni (bayt).</summary>
    public int MaxInfoReceive { get; set; } = 128;

    /// <summary>Oyna o'lchami (faqat 1 qo'llanadi).</summary>
    public int WindowSize { get; set; } = 1;

    /// <summary>
    /// SNRM ichida parametrlarni yuborish. Null — faqat standartdan (128/128/1) farq qilsa yuboriladi:
    /// ba'zi hisoblagichlar bo'sh SNRM'ni kutadi.
    /// </summary>
    public bool? SendSnrmParameters { get; set; }

    /// <summary>Bitta javob kadrini kutish vaqti (ms).</summary>
    public int ResponseTimeoutMs { get; set; } = 5000;

    /// <summary>Har kadr yuborilgandan keyingi qo'shimcha pauza (ms) — yo'nalish almashadigan modemlar uchun.</summary>
    public int SendDelayMs { get; set; }

    /// <summary>Boshqa mijoz manzili bilan nusxa.</summary>
    public HdlcSettings WithClientAddress(int clientAddress) => new()
    {
        ClientAddress = clientAddress,
        ServerAddress = ServerAddress,
        MaxInfoTransmit = MaxInfoTransmit,
        MaxInfoReceive = MaxInfoReceive,
        WindowSize = WindowSize,
        SendSnrmParameters = SendSnrmParameters,
        ResponseTimeoutMs = ResponseTimeoutMs,
        SendDelayMs = SendDelayMs,
    };
}
