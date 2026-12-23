# Psxbox.Dlms

DLMS/COSEM (IEC 62056) mijoz kutubxonasi. `Psxbox.Streams` dagi `IStream` ustida ishlaydi,
Gurux'ga bog'liq emas. Kod IEC 62056-46/-5-3/-6-2 va DLMS UA Green/Blue Book asosida yozilgan.

## Imkoniyatlar (0.3.0)

| Qatlam | Bor | Hozircha yo'q |
|---|---|---|
| Kanal | HDLC (SNRM/UA, DISC, I/RR, ikki tomonlama segmentatsiya, 1/2/4 baytli server manzili, qayta yuborish) | Wrapper (TCP 4059), Mode E (IEC 62056-21) |
| Assotsiatsiya | AARQ/AARE, LN: `None`, `Low` (LLS), HLS `High` (2), `HighMd5` (3), `HighSha1` (4), `HighGmac` (5, shifrlash bilan), `HighSha256` (6) | ECDSA (7), SN |
| Shifrlash | Security suite 0 (AES-GCM-128), global kalitlar, glo-ciphering (GET/SET/ACTION), autentifikatsiya va/yoki shifrlash, invocation counter (public client orqali o'qish) | Dedicated key, general-ciphering, suite 1/2 |
| Xizmatlar | GET normal, GET-with-list, blokli GET, selective access, ACTION normal, RLRQ (ixtiyoriy) | SET, blokli ACTION |
| Ma'lumot | A-XDR: barcha COSEM turlari, compact-array, date-time | |

API faqat asinxron, hamma joyda `CancellationToken`. Bitta `DlmsClient` bir vaqtda bitta so'rov
yuboradi (ichki qulf).

## Misol

```csharp
using Psxbox.Dlms;
using Psxbox.Dlms.Apdu;
using Psxbox.Dlms.Cosem;

// MyGateway DeviceDLMSSetting: ClientAddress, LogicalAddress, PhysicalAddress, Password
var settings = DlmsClientSettings.ForHdlc(clientAddress: 17, logicalAddress: 1, physicalAddress: 12345,
    DlmsAuthentication.Low, password: "00000000");
settings.Hdlc.ResponseTimeoutMs = 5000;
settings.RetryCount = 2;

await using var client = new DlmsClient(stream, settings, logger); // stream: IStream
await client.ConnectAsync(ct);

RegisterValue energy = await client.ReadRegisterAsync("1.0.1.8.0.255", ct); // qiymat × 10^scaler
DlmsDateTime clock = await client.ReadClockAsync(ct);

var columns = await client.ReadCaptureObjectsAsync("1.0.99.1.0.255", ct);
var rows = await client.ReadProfileByRangeAsync("1.0.99.1.0.255", from, to, ct);

await client.RemoteDisconnectAsync("0.0.96.3.10.255", ct);
await client.DisconnectAsync(ct);
```

Past darajadagi chaqiruvlar: `GetAsync(CosemAttribute)`, `GetResultAsync` (xato kodini exception'siz
qaytaradi), `GetListAsync`, `ActionAsync(CosemMethod, DlmsData?)`.

## HLS

```csharp
var settings = DlmsClientSettings.ForHdlc(48, 1, 12345, DlmsAuthentication.High);
settings.Password = hlsSecret;                // HLS maxfiy kaliti (16 bayt), konfiguratsiyadan
// settings.ClientSystemTitle = ...;              // HighSha256 uchun majburiy (8 bayt)
// settings.ManufacturerHlsFunction = MyFunc;     // mexanizm 2 boshqa algoritm bilan bo'lsa
await client.ConnectAsync(ct);
```

Ketma-ketlik (Green Book, 4 qadam): AARQ mijoz challenge'i (CtoS) bilan → AARE hisoblagich
challenge'i (StoC) bilan → Association LN (0.0.40.0.0.255) `reply_to_HLS_authentication` (metod 1)
ga f(StoC) → hisoblagich f(CtoS) qaytaradi va mijoz uni tekshiradi (`VerifyServerHlsResponse`).

- **Mexanizm 2** standartda ishlab chiqaruvchiga xos. Standart funksiya — `Hls.Aes128`
  (challenge nol bilan 16 baytga to'ldirilib, AES-128 ECB). Hisoblagichda tekshirilmagan.
- **3/4:** MD5/SHA-1(challenge ‖ kalit). **6:** SHA-256(kalit ‖ o'z ST ‖ boshqa ST ‖ boshqa challenge ‖ o'z challenge).
- Hisoblagich AARE da boshqa mexanizm qaytarsa, ogohlantirish logga yoziladi va xato xabarida ko'rsatiladi.

## Shifrlash (СПОДЭС Konfigurator va h.k.)

```csharp
var settings = DlmsClientSettings.ForHdlc(48, 1, 12345, DlmsAuthentication.HighGmac);
settings.ClientSystemTitle = clientSystemTitle;          // 8 bayt, majburiy
settings.Security = new DlmsSecuritySettings
{
    BlockCipherKey = guek,                               // 16 bayt, konfiguratsiyadan
    AuthenticationKey = gak,                             // 16 bayt, konfiguratsiyadan
    Policy = SecurityPolicy.AuthenticatedEncrypted,      // standart
    // ReadInvocationCounter = true (standart): ulanishdan oldin public client (16)
    // orqali 0.0.43.1.0.255 o'qiladi va mijoz IC = o'qilgan + 1
};
await client.ConnectAsync(ct);
```

- AARQ: LN-with-ciphering konteksti, calling-AP-title, glo-initiateRequest; AARE dagi
  glo-initiateResponse hisoblagich system title'i bilan ochiladi.
- Assotsiatsiyadan keyingi GET/ACTION (blokli uzatish ham) glo-teglar bilan yuboriladi; javoblar
  tekshiriladi, hisoblagich invocation counter'i oshmasa xato (takroriy javobdan himoya).
- HighGmac: f(StoC) = SC ‖ IC ‖ GMAC(SC ‖ AK ‖ StoC); hisoblagich javobi ham tekshiriladi.
- `DlmsSecuritySettings.InvocationCounter` har so'rovdan keyin oshadi — o'qish o'chirilgan bo'lsa
  uni saqlab borish kerak. Kalitlarni kodda yoki logda saqlamang.

## Manzillar

`HdlcServerAddress.FromLogicalPhysical(logical, physical)`:

- `logical = 0` — bitta baytli manzil (qiymati `physical`);
- ikkalasi ≤ 127 — 2 bayt;
- aks holda — 4 bayt (har biri 0..16383).

Mijoz manzili bitta bayt: `(client << 1) | 1`.

## Sana-vaqt

`deviation` ishorasi hisoblagichga qarab farq qiladi: `DlmsClientSettings.DeviationMode`
(`UtcMinusLocal` — Blue Book, UTC+5 → −300; `LocalMinusUtc` — teskari). Profil oralig'i sanalariga
deviation yozmaslik uchun `RangeIncludesDeviation = false`.

## Xatolar

- `DlmsAccessException` — atribut berilmadi (`Result`: Data-Access-Result)
- `DlmsActionException` — metod bajarilmadi
- `DlmsAssociationException` — AARQ rad etildi (masalan, noto'g'ri parol: `AuthenticationFailure`)
- `DlmsAuthenticationException` — HLS javobi rad etildi yoki hisoblagich javobi mos kelmadi
- `DlmsCipheringException` — shifrlangan javob tekshiruvdan o'tmadi (kalit, system title, takroriy IC)
- `DlmsServiceException` — exception-response / confirmed-service-error
- `HdlcException` — FRMR/DM, ketma-ketlik buzilishi
- `TimeoutException` — qayta yuborishlardan keyin ham javob yo'q
- `DlmsFormatException` — javob formati noto'g'ri

## Testlar

`Psxbox.Dlms.Tests` — kodlash vektorlari va `FakeMeter` (HDLC + xDLMS simulyatori, `IStream`) bilan
mijoz testlari: segmentatsiya, blokli uzatish, ro'yxat, profil oralig'i, ACTION, qayta yuborish, shovqin.

```bash
dotnet test Psxbox.Dlms.Tests
```
