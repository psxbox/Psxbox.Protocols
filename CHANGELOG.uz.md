# O'zgarishlar Tarixi

## [Unreleased]

### ✨ Qo'shildi

- `Psxbox.Dlms` 0.3.0: shifrlash — security suite 0 (AES-GCM-128), global kalitlar bilan glo-ciphering (AARQ/AARE, GET, ACTION, blokli uzatish), HLS-GMAC (mexanizm 5), invocation counter'ni public client orqali o'qish, takroriy javobdan himoya
- `Psxbox.Dlms` 0.2.0: HLS autentifikatsiya (shifrlashsiz) — `High` (mexanizm 2, standart AES-128, o'z funksiyani ulash mumkin), `HighMd5`, `HighSha1`, `HighSha256`; hisoblagich javobi tekshiriladi, AARE dagi mexanizm logga yoziladi
- Yangi `Psxbox.Dlms` loyihasi: o'z DLMS/COSEM mijozimiz (`IStream` ustida, Gurux'siz) — HDLC (1/2/4 baytli manzil, segmentatsiya), AARQ/AARE (None, LLS), GET (normal, with-list, blokli), profil oralig'i (range_descriptor), ACTION. `Psxbox.GuruxDLMS` hozircha o'zgarmaydi
- `Psxbox.Dlms.Tests` va GitHub Actions CI (barcha loyihalarni yig'ish + testlar)
- TE73: ishorali qiymatlar (`signed`, avvalgi `ignoreLastBit` o'rniga), hex registerlar (`0001FF00`), `AA` manzil niqobi

### 🐛 Tuzatildi

- TE73: so'rov oldidan DL/T 645-2007 talab qilgan 4 ta `FE` bayti yuboriladi
- TE73: 12 raqamdan qisqa ID nol bilan to'ldiriladi; noto'g'ri ID/register yuborishdan oldin xato beradi
- TE73: `D1` javobidagi xato kodi izohi bilan `TE73ResponseException` sifatida chiqariladi — aloqa xatosidan farqlash mumkin
- TE73 README: registerlar, ID formati va port sozlamalari standartga moslandi

---

## [3.1.0] - 2026-12-23

### ⚠️ Diqqat

- Avval doim xato bergan FC15 (barcha transport) va TCP'dagi FC16 endi qurilmaga **haqiqatan yozadi**. Yangilashdan oldin sozlamalardagi `fc=15` va `fc=16` so'rovlarini tekshiring

### ✨ Qo'shildi

- Modbus: nostandart funksiyalar — `ModbusMaster.ExecuteCustomFunction` va RTU javob uzunligi qoidasi `ModbusResponseLength` (`Fixed`, `Prefixed`, `UntilSilence`)
- Modbus TCP: FC15 va FC16 (avval `NotImplementedException`)

### 🐛 Tuzatildi

- Modbus FC15: bayt soni noto'g'ri hisoblanib, har doim "Invalid values array length" chiqardi; coil qiymatlari nolga aylanardi
- Modbus FC16: 127 dan ko'p registrda bayt soni toshib, buzuq kadr ketardi — endi yuborishdan oldin xato beradi
- Modbus ASCII: standart bayt sonini yozadigan qurilmalardan o'qish; 0x00FF dan katta manzilga yozish tasdig'i; xato javobida `ModbusException`

---

## [3.0.0] - 2026-12-16

### 💥 BREAKING

- `GXDLMSReader` va `GXStream` olib tashlandi — `DLMSReader` (async, `IStream` bilan to'g'ridan-to'g'ri) ishlatiladi

### ✨ Qo'shildi

- CE208: hisoblagich soatini o'rnatish (`SetWatch`)
- CE30X: `IReader.ParseArchiveTimestamp` va yuklama profili; CE303 yuklama profili (DATGR/TAVER/status), PHASE jurnali va `PhaseStatus` dekoderi; jurnal sig'imi IDENT versiyasidan; CE301 yoqildi; `GetPowerStatuses`; CE303 POWEP/POWEQ/COS_f/TAN_f
- Mercury: `Open`ga ixtiyoriy urinishlar soni; `MercuryResponseException` (hisoblagich holat kodi bilan)
- Modbus: standart exception kodlari nomlari (05, 06, 08, 0A, 0B), aniq `ModbusException`

### 🐛 Tuzatildi

- Mercury: xato yoki "ma'lumot yo'q" javobida to'liq timeout kutilmaydi, xatolar yutilmaydi; hisoblagich xato kodi qayta urinishsiz chiqariladi
- DLMS: "Rejected" javobida qayta yuborish `RetryCount` bilan cheklandi (avval cheksiz rekursiya)
- DLMS: `Console` o'rniga `ILogger`, shifrlash kalitlari loglanmaydi; sertifikat qidiruvi yangilandi
- CE30X: qayta ulanish natijasi tekshiriladi (avtorizatsiyasiz sessiyada so'rov yuborilmaydi); `Dispose` stream bilan ishlamaydi, `DisposeAsync` sessiyani yopadi
- CE303: DATGR sanalari nol'siz formatda ham o'qiladi; CE308 protokol audit tuzatishlari (PROFI/LST04/uStatRec/LNE hex); ERRxx ishlovi tiklandi

### 🚀 Optimallashtirildi

- DLMS qat'iy kutishsiz, Gurux 9 ga o'tish; CE30X async profil; Modbus `CancellationToken` qo'llab-quvvatlashi
- CE30X'da Ordinal taqqoslash, TE73'da `FrozenDictionary`

### 🔄 O'zgartirildi

- `Microsoft.Extensions.Logging.Abstractions` 11.0.1 va boshqa NuGet paketlar yangilandi

---

## [2.2.0] - 2026-07-27

### ✨ Qo'shildi

- `ReaderCE208` to'liq qo'llab-quvvatlanishi: o'lchov va joriy energiya, arxiv sanalari (DATED/DATEM/DATEP), yuklama profili (GRAPE/VPR25), davr oxiri (ENDPE/ENMPE), quvvat holatlari (LOG01-03), rele boshqaruvi (RCTL1)
- `CE208Function` enum qo'shildi
- `IReader` interfeysiga rele boshqaruv metodlari qo'shildi (`SwitchRelayOn`, `SwitchRelayOff`)
- `BaseReader` ga virtual `SendWrite` metodi qo'shildi
- `CommonIEC61107.SendWrite` — W1 yozish oqimi (ACK/ERR qayta ishlash)
- `BaseReader.GetRecordDateTime` — yozuv vaqtini hisoblash metodi
- `IecQueryException` sinfi — IEC so'rov xatoliklari uchun
- CE30X arxivlarini kesh bilan qo'llab-quvvatlash

### 🐛 Tuzatildi

- `SendAndGet` metodlari DEFAULT_END o'rniga ETX ishlatadigan qilindi
- `BaseReader` — ulanishdan oldin uzish qo'shildi (konfliktlarni oldini olish)
- `CommonIEC61107` — yozishdan oldin kechikish oshirildi
- `ReaderCE308CAS` — yuklama profili indeksini hisoblash va vaqtni qayta ishlash to'g'rilandi
- `ReaderCE208` — `LoadProfilePeriodInMinutes`, `LoadProfileCountPerRequest` va `GetLoadProfileFunctions` metodlari to'g'rilandi
- `ReaderCE208` — real qurilma testlarida topilgan xatolar bartaraf etildi
- `ReaderCE208` — `ERRxx` javoblari bare ETX bilan tugash muammosi hal qilindi
- `ReaderCE208` — `GetPowerS/GetPowerR` ERRxx javobini tozalab ko'rsatish
- `RocMaster.GetParameters` — "hex" qo'riqchisi "ascii" bilan birga qo'shildi

### 🚀 Optimallashtirildi

- `RocMaster.GetParameters` va `RocProtocol.Requests` optimallashtirildi

### 🔄 O'zgartirildi

- `Microsoft.Extensions.Logging.Abstractions` paketi `10.0.8` va `10.0.9` versiyalariga yangilandi (CE30XProtocol, RocProtocol)
- `IReader.GetLoadProfiles` metodi imzosi yaxshilandi

---

## [2.1.0] - 2026-04-22

### ✨ Qo'shildi

- `StreamReceiveExtensions` kengaytmasi qo'shildi — `ReceiveAsync` metodi orqali oqimdan ma'lumotlarni asenkron olish uchun

### 🔄 O'zgartirildi

- `CloseAsync` metodidagi uzilish logikasi soddalashtirildi
- `Microsoft.Extensions.Logging.Abstractions` paketi `10.0.7` versiyasiga yangilandi (CE30XProtocol, RocProtocol)
- Gurux paketlari yangilandi: `Gurux.DLMS`, `Gurux.Net` (GuruxDLMS)

### 🐛 Tuzatildi

- `WaitTime` ni 1000 ga ko'paytirish xatoligi bartaraf etildi; xato xabarlari yaxshilandi

### 🔄 O'zgartirildi (kod sifati)

- `ReaderCE301.cs`, `ReaderCE308.cs`, `ReaderCE308CAS.cs`, `GXDLMSReader.cs`, `ModbusRTUWrapper.cs` fayllaridan ishlatilmagan `using` direktivalari olib tashlandi

---
