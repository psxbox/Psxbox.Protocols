namespace Psxbox.Dlms.Apdu;

/// <summary>
/// xDLMS conformance bloki (Green Book). Bit raqami n → niqob 1 &lt;&lt; (23 − n),
/// ya'ni 3 baytli BIT STRING'ning birinchi biti eng katta.
/// </summary>
[Flags]
public enum Conformance : uint
{
    None = 0,
    GeneralProtection = 1u << (23 - 1),
    GeneralBlockTransfer = 1u << (23 - 2),
    Read = 1u << (23 - 3),
    Write = 1u << (23 - 4),
    UnconfirmedWrite = 1u << (23 - 5),
    DeltaValueEncoding = 1u << (23 - 6),
    Attribute0SupportedWithSet = 1u << (23 - 8),
    PriorityManagementSupported = 1u << (23 - 9),
    Attribute0SupportedWithGet = 1u << (23 - 10),
    BlockTransferWithGetOrRead = 1u << (23 - 11),
    BlockTransferWithSetOrWrite = 1u << (23 - 12),
    BlockTransferWithAction = 1u << (23 - 13),
    MultipleReferences = 1u << (23 - 14),
    InformationReport = 1u << (23 - 15),
    DataNotification = 1u << (23 - 16),
    Access = 1u << (23 - 17),
    ParameterizedAccess = 1u << (23 - 18),
    Get = 1u << (23 - 19),
    Set = 1u << (23 - 20),
    SelectiveAccess = 1u << (23 - 21),
    EventNotification = 1u << (23 - 22),
    Action = 1u << (23 - 23),

    /// <summary>LN mijoz uchun odatiy taklif: 0x007E1F.</summary>
    DefaultLn = PriorityManagementSupported | Attribute0SupportedWithGet | BlockTransferWithGetOrRead
        | BlockTransferWithSetOrWrite | BlockTransferWithAction | MultipleReferences
        | Get | Set | SelectiveAccess | EventNotification | Action,
}

/// <summary>Autentifikatsiya mexanizmi (hozircha None va LLS).</summary>
public enum DlmsAuthentication
{
    /// <summary>Parolsiz (odatda public client 16).</summary>
    None = 0,
    /// <summary>Low Level Security — parol AARQ ichida ochiq yuboriladi.</summary>
    Low = 1,
}

/// <summary>Data-Access-Result (GET/SET javobi).</summary>
public enum DataAccessResult : byte
{
    Success = 0,
    HardwareFault = 1,
    TemporaryFailure = 2,
    ReadWriteDenied = 3,
    ObjectUndefined = 4,
    ObjectClassInconsistent = 9,
    ObjectUnavailable = 11,
    TypeUnmatched = 12,
    ScopeOfAccessViolated = 13,
    DataBlockUnavailable = 14,
    LongGetAborted = 15,
    NoLongGetInProgress = 16,
    LongSetAborted = 17,
    NoLongSetInProgress = 18,
    DataBlockNumberInvalid = 19,
    OtherReason = 250,
}

/// <summary>Action-Result (ACTION javobi).</summary>
public enum ActionResult : byte
{
    Success = 0,
    HardwareFault = 1,
    TemporaryFailure = 2,
    ReadWriteDenied = 3,
    ObjectUndefined = 4,
    ObjectClassInconsistent = 9,
    ObjectUnavailable = 11,
    TypeUnmatched = 12,
    ScopeOfAccessViolated = 13,
    DataBlockUnavailable = 14,
    LongActionAborted = 15,
    NoLongActionInProgress = 16,
    OtherReason = 250,
}

/// <summary>AARE natijasi.</summary>
public enum AssociationResult : byte
{
    Accepted = 0,
    RejectedPermanent = 1,
    RejectedTransient = 2,
}

/// <summary>AARE acse-service-user diagnostikasi.</summary>
public enum AcseServiceUserDiagnostic : byte
{
    Null = 0,
    NoReasonGiven = 1,
    ApplicationContextNameNotSupported = 2,
    CallingApTitleNotRecognized = 3,
    CallingApInvocationIdentifierNotRecognized = 4,
    CallingAeQualifierNotRecognized = 5,
    CallingAeInvocationIdentifierNotRecognized = 6,
    CalledApTitleNotRecognized = 7,
    CalledApInvocationIdentifierNotRecognized = 8,
    CalledAeQualifierNotRecognized = 9,
    CalledAeInvocationIdentifierNotRecognized = 10,
    AuthenticationMechanismNameNotRecognised = 11,
    AuthenticationMechanismNameRequired = 12,
    AuthenticationFailure = 13,
    AuthenticationRequired = 14,
}
