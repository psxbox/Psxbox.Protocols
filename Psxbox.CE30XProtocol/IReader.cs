namespace Psxbox.CE30XProtocol;

public interface IReader : IDisposable
{
    /// <summary>
    /// Hisoblagich ID
    /// </summary>
    string ID { get; }

    /// <summary>
    /// Bog'lanish
    /// </summary>
    /// <returns><b>true</b> bo'lsa bog'landi, aks holda yo'q</returns>
    Task<bool> Connect();

    /// <summary>
    /// Sessiyani tugatish
    /// </summary>
    Task Disconnect();

    /// <summary>
    /// Hisoblagich soatini o'qish
    /// </summary>
    /// <returns></returns>
    Task<DateTimeOffset> GetWatch();

    /// <summary>
    /// Hisoblagich soati va sanasini o'rnatish (W1 yozish komandasi).
    /// Qiymat hisoblagich vaqt mintaqasiga (UTC+5) o'tkazib yoziladi.
    /// </summary>
    /// <param name="dateTime">O'rnatiladigan vaqt</param>
    Task SetWatch(DateTimeOffset dateTime);

    /// <summary>
    /// Elektr linyasini joriy chastotasini o'qish
    /// </summary>
    /// <returns></returns>
    Task<double> GetFrequency();

    /// <summary>
    /// Fazalardagi tok kuchi
    /// </summary>
    Task<(double a, double b, double c)> GetCurrent();

    /// <summary>
    /// Fazalardagi kuchlanish
    /// </summary>
    Task<(double a, double b, double c)> GetVoltage();

    /// <summary>
    /// To'liq quvvat, kVA
    /// </summary>
    Task<(double a, double b, double c, double sum)> GetPowerS();

    /// <summary>
    /// Aktiv quvvat, kW
    /// </summary>
    Task<(double a, double b, double c, double sum)> GetPowerA();

    /// <summary>
    /// Reaktiv quvvat, kVar
    /// </summary>
    Task<(double a, double b, double c, double sum)> GetPowerR();

    /// <summary>
    /// Tok kuchi va kuchlanish burchagi, ℃
    /// </summary>
    Task<(double a, double b, double c)> GetCorIU();

    /// <summary>
    /// Fazalar burchagi, ℃
    /// </summary>
    Task<(double ab, double bc, double ca)> GetCorUU();

    /// <summary>
    /// Period (kun, oy, yil va h.k.) oxiri ma'lumotlarini olish
    /// </summary>
    /// <param name="ago">Joriy davrdan necha davr avval</param>
    /// <param name="func">Funksiya. Bu yerda hamma funksiyani ham ishlatib bo'lmaydi.
    ///     Faqat kun, oy, yil va shunga o'xshash arxivlarni olish funksiyalari ishlatiladi.</param>
    /// <param name="args">Qo'shimcha parametrlar (bazi readerlarda ishlatilishi mumkin)</param>
    /// <returns>Tuple ko'rinishida (Date, Summa, T1 tarif, T2 tarif, T3 tarif, T4 tarif)</returns>
    Task<(string date, double tSum, double t1, double t2, double t3, double t4)> GetEndOfPeriod(
        ushort ago, string func, params string[] args);

    /// <summary>
    /// <see cref="GetEndOfPeriod"/> qaytargan sana qatorini davr oxiridagi vaqtni parse qilish.
    /// Sana formati har modelda farq qiladi, shuning uchun parse qoidalari o'z reader turida.
    /// </summary>
    /// <param name="date"><see cref="GetEndOfPeriod"/> qaytargan sana qatori</param>
    /// <param name="archiveType">Arxiv turi</param>
    /// <returns>Davr oxiridagi vaqt (hisoblagich vaqt mintaqasida, UTC+5)</returns>
    DateTimeOffset ParseArchiveTimestamp(string date, ArchiveType archiveType);

    /// <summary>
    /// Yuklama profilining bir yozuvdagi davri (daqiqalarda)
    /// </summary>
    int LoadProfilePeriodInMinutes { get; }

    /// <summary>
    /// Bitta so'rovda o'qiladigan yuklama profili yozuvlari soni
    /// </summary>
    int LoadProfileCountPerRequest { get; }

    /// <summary>
    /// Profil parametrlarini (interval / kunlik yozuvlar soni) hisoblagichdan asinxron o'qib keshlaydi.
    /// <see cref="LoadProfilePeriodInMinutes"/> va <see cref="LoadProfileCountPerRequest"/> sinxron
    /// property'lar: keshlanmagan bo'lsa ular I/O ni sync-over-async bilan bajaradi va thread pool
    /// thread'ini javob kelguncha bloklaydi. Shuning uchun ulardan oldin shu metod chaqirilishi kerak.
    /// </summary>
    Task PrepareLoadProfileAsync() => Task.CompletedTask;

    /// <summary>
    /// Arhiv yozuvlari sanalarini o'qish
    /// </summary>
    /// <param name="func">Funksiya. Bu yerda LST01, LST02, LST03, LST04 kabi funksiyalarni ishlatish
    /// mumkin.</param>
    /// <returns>Sanalar ro'yxati</returns>
    Task<IEnumerable<string>> GetListOfArchiveTimes(string func);

    /// <summary>
    /// Профиль нагрузки (получасовка) funksiyalarining ro'yxati
    /// </summary>
    /// <returns> 
    /// string[] ko'rinishida funksiyalar ro'yxati.
    /// </returns>
    string[] GetLoadProfileFunctions();

    /// <summary>
    /// профиль нагрузки (получасовка)
    /// </summary>
    /// <param name="daysAgo">Joriy kundan necha kun avval, agar 0 bo'lsa shu kun</param>
    /// <param name="fromRecord">Shu kundagi qaysi yozuvdan o'qish kerakligi</param>
    /// <param name="func">Funksiya. VPR01, VPR02, VPR03, VPR04 funksiyalarni ishlatish kerak.</param>
    [Obsolete("Use the GetLoadProfiles overload instead")]
    /// <returns></returns>
    Task<(string date, IEnumerable<(double, short)> data)> GetLoadProfiles(ushort daysAgo,
        short fromRecord, string func);

    /// <summary>
    /// Yuklama profilini o'qish
    /// </summary>
    /// <param name="lastReadedDate">Oxirgi o'qilgan vaqt</param>
    /// <param name="deviceDateTime">Qurilma vaqti</param>
    /// <param name="func">Funksiya</param>
    /// <returns></returns>
    Task<IEnumerable<(DateTimeOffset dateTime, double value, short status)>> GetLoadProfiles(DateTimeOffset lastReadedDate,
        DateTimeOffset deviceDateTime, string func);

    /// <summary>
    /// LNE04 - Poyavleniye i propadaniye silovogo pitaniya schetchika, 
    /// LNE05 - Polnoe propadaniya pitaniya,
    /// LNE22 - Sostoyaniye litevogo elementa pitaniya
    /// CE208 uchun LOG03 (epochSeconds recNo)
    /// </summary>
    /// <param name="func">Funksiya. LNE04, LNE05, LNE22 yoki LOG03</param>
    /// <returns>recNo: CE308 da qurilma recNo, CE208 da epochSeconds</returns>
    Task<IEnumerable<(long recNo, DateTimeOffset dateTime, byte status)>> GetPowerStatuses(string func);

    /// <summary>
    /// Quvvat holati jurnallari funksiyalari ro'yxati.
    /// CE308: LNE04/LNE05/LNE22, CE208: LOG03, boshqalar: bo'sh
    /// </summary>
    string[] GetPowerStatusFunctions();

    /// <summary>
    /// Yig'ilgan aktiv energiya +
    /// </summary>
    /// <returns>Summa va tariflar bo'yish qiymatlar</returns>
    Task<(double sum, double t1, double t2, double t3, double t4)> GetActiveEnergyIn(bool forCurrentPeriod = false, string period = "day");

    /// <summary>
    /// Yig'ilgan aktiv energiya -
    /// </summary>
    /// <returns>Summa va tariflar bo'yish qiymatlar</returns>
    Task<(double sum, double t1, double t2, double t3, double t4)> GetActiveEnergyOut(bool forCurrentPeriod = false, string period = "day");

    /// <summary>
    /// Yig'ilgan reaktiv energiya +
    /// </summary>
    /// <returns>Summa va tariflar bo'yish qiymatlar</returns>
    Task<(double sum, double t1, double t2, double t3, double t4)> GetReactiveEnergyIn(bool forCurrentPeriod = false, string period = "day");

    /// <summary>
    /// Yig'ilgan reaktiv energiya -
    /// </summary>
    /// <returns>Summa va tariflar bo'yish qiymatlar</returns>
    Task<(double sum, double t1, double t2, double t3, double t4)> GetReactiveEnergyOut(bool forCurrentPeriod = false, string period = "day");

    string[] GetEndOfDayFunctions();
    string[] GetEndOfMonthFunctions();
    string[] GetEndOfYearFunctions();
    string[] GetCurrentDayFunctions();
    string[] GetCurrentMonthFunctions();
    string[] GetCurrentYearFunctions();

    /// <summary>
    /// Yuklama relesini yoqish
    /// </summary>
    Task RelayOn();

    /// <summary>
    /// Yuklama relesini o'chirish
    /// </summary>
    Task RelayOff();

    /// <summary>
    /// Rele holatini o'qish
    /// </summary>
    /// <returns><b>true</b> - rele yoniq, <b>false</b> - o'chiq</returns>
    Task<bool> GetRelayState();
}
