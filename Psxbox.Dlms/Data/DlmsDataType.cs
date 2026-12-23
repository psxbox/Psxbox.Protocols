namespace Psxbox.Dlms.Data;

/// <summary>COSEM ma'lumot turlari teglari (Blue Book, "Data" CHOICE).</summary>
public enum DlmsDataType : byte
{
    Null = 0,
    Array = 1,
    Structure = 2,
    Boolean = 3,
    BitString = 4,
    Int32 = 5,          // double-long
    UInt32 = 6,         // double-long-unsigned
    OctetString = 9,
    VisibleString = 10,
    Utf8String = 12,
    Bcd = 13,
    Int8 = 15,          // integer
    Int16 = 16,         // long
    UInt8 = 17,         // unsigned
    UInt16 = 18,        // long-unsigned
    CompactArray = 19,
    Int64 = 20,         // long64
    UInt64 = 21,        // long64-unsigned
    Enum = 22,
    Float32 = 23,
    Float64 = 24,
    DateTime = 25,
    Date = 26,
    Time = 27,
    DontCare = 255,
}
