namespace Psxbox.Dlms;

/// <summary>
/// xDLMS APDU'larini tashuvchi qatlam (HDLC, keyinchalik wrapper). Qatlam o'zining segmentatsiyasini
/// o'zi bajaradi: <see cref="SendReceiveAsync"/> to'liq APDU yuboradi va to'liq javob APDU qaytaradi.
/// </summary>
public interface IDlmsTransport
{
    /// <summary>Kanal ulanishini o'rnatadi (HDLC: SNRM/UA).</summary>
    Task OpenAsync(CancellationToken cancellationToken = default);

    /// <summary>APDU yuboradi va javob APDU'ni qaytaradi.</summary>
    Task<byte[]> SendReceiveAsync(byte[] apdu, CancellationToken cancellationToken = default);

    /// <summary>Kanal ulanishini yopadi (HDLC: DISC). Javob kelmasa ham xato bermaydi.</summary>
    Task CloseAsync(CancellationToken cancellationToken = default);

    /// <summary>Javob kelmaganda qancha marta qayta yuborish.</summary>
    int RetryCount { get; set; }
}
