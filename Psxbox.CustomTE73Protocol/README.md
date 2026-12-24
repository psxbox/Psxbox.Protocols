# Psxbox.CustomTE73Protocol

TE73 elektr hisoblagichlaridan **DL/T 645-2007** protokoli bo'yicha ma'lumot o'qish (`0x11` buyrug'i).

> TE73 ishlab chiqaruvchisining protokol hujjati topilmagan: moslik standart matni va real hisoblagich javoblari bilan tekshirilgan.
> Boshqa modifikatsiyalar boshqa protokolda ishlashi mumkin.

## Foydalanish

```csharp
using Psxbox.CustomTE73Protocol;

var reader = new ReaderTE73(stream); // IStream (Psxbox.Streams)

// Aktiv energiya: "00123456" → × 0.01 = 1234.56 kWh
string energy = await reader.ReadDataAsync("123456789012", "00010000");

// Ishorali qiymat (tok, quvvat, cos φ): manfiy bo'lsa "-000420"
string power = await reader.ReadDataAsync("123456789012", "02030000", signed: true);
```

| Parametr | Tavsif |
|---|---|
| `id` | 12 tagacha raqam; qisqasi chapdan nol bilan to'ldiriladi. `AA` juftligi — istalgan qiymat niqobi |
| `register` | 8 ta hex belgi (DI3 DI2 DI1 DI0) |
| `signed` | Yuqori bit ishora: 1 bo'lsa natija manfiy. Jadvaldagi "Ishorali" registerlarda yoqing |

Natija kasr nuqtasiz qaytadi, uni register koeffitsiyentiga (Scale) ko'paytirish kerak.

## Registerlar

| Register | Qiymat | Bayt | Scale | Ishorali |
|---|---|---|---|---|
| `00000000` | Yig'indi aktiv energiya, kWh | 4 | 0.01 | ha |
| `00010000` | Aktiv energiya (to'g'ri), kWh | 4 | 0.01 | |
| `00020000` | Aktiv energiya (teskari), kWh | 4 | 0.01 | |
| `00030000` | Reaktiv energiya 1, kvarh | 4 | 0.01 | ha |
| `00010100`, `00010200`, ... | Aktiv energiya, tarif 1, 2, ... | 4 | 0.01 | |
| `02010100` / `02010200` / `02010300` | Kuchlanish A/B/C, V | 2 | 0.1 | |
| `02020100` / `02020200` / `02020300` | Tok A/B/C, A | 3 | 0.001 | ha |
| `02010100` / `02010200` / `02010300` | Kuchlanish A/B/C, V | 2 | 0.1 | ✅ |
| `02020100` / `02020200` / `02020300` | Tok A/B/C, A | 3 | 0.001 | ✅ faqat musbat qiymat ko'rilgan |
| `02030000` | Jami aktiv quvvat, kW | 3 | 0.0001 | ✅ Scale U × I × cos φ yig'indisi bilan tasdiqlangan; faqat musbat qiymat ko'rilgan |
| `02040000` | Jami reaktiv quvvat, kvar | 3 | 0.0001 | ✅ faqat musbat qiymat ko'rilgan |
| `02040000` | Jami reaktiv quvvat, kvar | 3 | 0.0001 | ha |
| `02050000` | Jami to'liq quvvat, kVA | 3 | 0.0001 | ha |
| `02060000`, `02060100` / `02060200` / `02060300` | Quvvat koeffitsiyenti: o'rtacha, A/B/C | 2 | 0.001 | ✅ faqat musbat qiymat ko'rilgan |
| `02800002` | Chastota, Hz | 2 | 0.01 | ✅ |
| `02800002` | Chastota, Hz | 2 | 0.01 | |

Quvvat, tok va cos φ uchun faza qiymatlari: DI1 = `01` (A), `02` (B), `03` (C).

## Real hisoblagichda sinalgan registerlar

2026-12-24 da **bitta** TE73 da sinalgan. Boshqa modifikatsiyalarda ro'yxat farq qilishi mumkin, shuning uchun
yangi modelda qayta tekshiring.

### Javob beradi

| Register | Qiymat | Bayt | Scale | Natija |
|---|---|---|---|---|
| `00010000` | Aktiv energiya (to'g'ri), kWh | 4 | 0.01 | ✅ |
| `00010100`, `00010200` | 1 va 2-tarif energiyasi, kWh | 4 | 0.01 | ✅ |
| `00020000` | Aktiv energiya (teskari), kWh | 4 | 0.01 | ✅ |
| `00030000`, `00040000` | Reaktiv energiya 1 va 2, kvarh | 4 | 0.01 | ✅ faqat musbat qiymat ko'rilgan |
| `02010100` / `02010200` / `02010300` | Kuchlanish A/B/C, V | 2 | 0.1 | ✅ |
| `02020100` / `02020200` / `02020300` | Tok A/B/C, A | 3 | 0.001 | ✅ faqat musbat qiymat ko'rilgan |
| `02030000` | Jami aktiv quvvat, kW | 3 | 0.0001 | ✅ Scale U × I × cos φ yig'indisi bilan tasdiqlangan; faqat musbat qiymat ko'rilgan |
| `02040000` | Jami reaktiv quvvat, kvar | 3 | 0.0001 | ✅ faqat musbat qiymat ko'rilgan |
| `02060000`, `02060100` / `02060200` / `02060300` | Quvvat koeffitsiyenti: o'rtacha, A/B/C | 2 | 0.001 | ✅ faqat musbat qiymat ko'rilgan |
| `02800002` | Chastota, Hz | 2 | 0.01 | ✅ |
| `04000102` | Hisoblagich soati, `hhmmss` | 3 | 1 | ✅ |
| `00010001`, `00010002`, `0001000C` | **Oylik arxiv:** 1, 2 va 12 davr oldingi energiya, kWh | 4 | 0.01 | ✅ `00010003`–`0001000B` sinalmagan |
| `05060001`, `05060002` | Kunlik yozuv vaqti, `YYMMDDhhmm` | 5 | 1 | ⚠️ ikkalasi bir xil vaqt qaytardi, ishonib bo'lmaydi |

### "So'ralgan ma'lumot yo'q" (`D1`, ERR=`02`)

| Register | Qiymat |
|---|---|
| `05060101` | Kunlik arxiv: aktiv energiya |
| `0506FF01` | Kunlik arxiv: to'liq blok |
| `05040101` | Soatlik arxiv: aktiv energiya |
| `05000001`, `05000002` | Vaqtli muzlatish arxivi: yozuv vaqti |
| `05000101`, `05000102` | Vaqtli muzlatish arxivi: aktiv energiya |
| `04001203` | Kunlik yozuv vaqti sozlamasi |
| `04000B01` | Hisob davri yopiladigan kun va soat |

### Xulosa

- **Oylik energiya** arxivdan olinadi (`00010001`, oxirgi yopilgan davr). Davr qaysi kuni yopilishini hisoblagich
  bermaydi: registerni har kuni o'qib, qiymat o'zgargan kundan aniqlash mumkin
- **Kunlik va soatlik energiya arxivi topilmadi**: `00010000` ni jadval bo'yicha o'qib, farqini hisoblash kerak
- So'rov `FE` baytlari bilan ham, ularsiz ham javob oladi; javob `FE FE FE FE` bilan boshlanadi

## Freym

```
So'rov: FE FE FE FE | 68 | A0..A5 | 68 | 11 | 04 | DI0..DI3 | CS | 16
Javob:  FE FE FE FE | 68 | A0..A5 | 68 | 91 | L  | DI0..DI3 + data | CS | 16
Xato:   FE FE FE FE | 68 | A0..A5 | 68 | D1 | 01 | ERR | CS | 16
```

- Manzil — 6 bayt BCD, kichik bayt oldin
- Data maydonining har baytiga `0x33` qo'shiladi
- CS — birinchi `68` dan CS gacha baytlar yig'indisi mod 256; `FE` baytlari kirmaydi
- Port: standart bo'yicha RS-485 odatiy tezligi 2400 bps, 8E1. Haqiqiy qiymatni hisoblagichdan tekshiring

## Cheklovlar

- Faqat o'qish; yozish buyruqlari yo'q
- Bir nechta freymli javoblar (`B1` / `12`) qo'llab-quvvatlanmaydi
- Blok registerlari (`FF`) bitta uzluksiz qator bo'lib qaytadi, qiymatlarga ajratilmaydi

## Litsenziya

MIT License
