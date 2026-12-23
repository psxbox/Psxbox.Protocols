namespace Psxbox.Dlms.Apdu;

/// <summary>Hisoblagich atributni bermadi (Data-Access-Result ≠ success).</summary>
public class DlmsAccessException(DataAccessResult result, string message) : DlmsException(message)
{
    public DataAccessResult Result { get; } = result;
}

/// <summary>ACTION muvaffaqiyatsiz (Action-Result ≠ success).</summary>
public class DlmsActionException(ActionResult result, string message) : DlmsException(message)
{
    public ActionResult Result { get; } = result;
}

/// <summary>Assotsiatsiya (AARQ/AARE) rad etildi.</summary>
public class DlmsAssociationException(AssociationResult result, byte diagnostic, string message) : DlmsException(message)
{
    public AssociationResult Result { get; } = result;
    /// <summary>acse-service-user yoki acse-service-provider diagnostika qiymati.</summary>
    public byte Diagnostic { get; } = diagnostic;
}

/// <summary>Hisoblagich exception-response yoki confirmed-service-error qaytardi.</summary>
public class DlmsServiceException(string message) : DlmsException(message);

/// <summary>HLS: hisoblagich javobi tekshiruvdan o'tmadi yoki reply_to_HLS_authentication rad etildi.</summary>
public class DlmsAuthenticationException(string message) : DlmsException(message);
