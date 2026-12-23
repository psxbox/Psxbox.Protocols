# Psxbox.Dlms

DLMS/COSEM (IEC 62056) mijoz kutubxonasi. `Psxbox.Streams` dagi `IStream` ustida ishlaydi,
Gurux'ga bog'liq emas. Kod IEC 62056-46/-5-3/-6-2 va DLMS UA Green/Blue Book asosida yozilgan.

## Imkoniyatlar (0.1.0)

| Qatlam | Bor | Hozircha yo'q |
|---|---|---|
| Kanal | HDLC (SNRM/UA, DISC, I/RR, ikki tomonlama segmentatsiya, 1/2/4 baytli server manzili, qayta yuborish) | Wrapper (TCP 4059), Mode E (IEC 62056-21) |
| Assotsiatsiya | AARQ/AARE, LN, shifrlashsiz, `None` va `Low` (LLS) | HLS, shifrlash, SN |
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
