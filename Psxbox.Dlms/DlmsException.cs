namespace Psxbox.Dlms;

/// <summary>Psxbox.Dlms xatolarining asosiy sinfi.</summary>
public class DlmsException : Exception
{
    public DlmsException(string message) : base(message) { }
    public DlmsException(string message, Exception inner) : base(message, inner) { }
}

/// <summary>Kelgan ma'lumot DLMS formatiga mos emas.</summary>
public class DlmsFormatException(string message) : DlmsException(message);
