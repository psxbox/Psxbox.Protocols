namespace Psxbox.Dlms.Tests;

internal static class Hex
{
    /// <summary>"7E A0 07" kabi bo'shliqli hex matndan baytlar.</summary>
    public static byte[] B(string hex) => Convert.FromHexString(hex.Replace(" ", "").Replace("\n", "").Replace("\r", ""));
}
