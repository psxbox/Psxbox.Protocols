namespace Psxbox.Dlms;

/// <summary>COSEM interfeys sinflari (Blue Book) — eng ko'p ishlatiladiganlari.</summary>
public static class CosemClass
{
    public const ushort Data = 1;
    public const ushort Register = 3;
    public const ushort ExtendedRegister = 4;
    public const ushort DemandRegister = 5;
    public const ushort ProfileGeneric = 7;
    public const ushort Clock = 8;
    public const ushort AssociationLN = 15;
    public const ushort DisconnectControl = 70;
}

/// <summary>COSEM obyekt atributiga havola (LN referencing): sinf, logical name, atribut raqami.</summary>
public readonly record struct CosemAttribute(ushort ClassId, ObisCode LogicalName, sbyte AttributeId)
{
    public override string ToString() => $"{ClassId}/{LogicalName}/{AttributeId}";
}

/// <summary>COSEM obyekt metodiga havola (ACTION uchun).</summary>
public readonly record struct CosemMethod(ushort ClassId, ObisCode LogicalName, sbyte MethodId)
{
    public override string ToString() => $"{ClassId}/{LogicalName}/m{MethodId}";
}
