namespace ZoatStudio.Schema;

/// <summary>ZS1xxx codes. Keep in step with docs/diagnostics.md.</summary>
public static class DiagnosticCodes
{
    public const string NotReadable = "ZS1001";
    public const string DtdNotAllowed = "ZS1002";
    public const string XsdError = "ZS1003";
    public const string XsdWarning = "ZS1004";
    public const string NoRootElement = "ZS1005";
    public const string AmbiguousRoot = "ZS1006";
    public const string InconsistentTypes = "ZS1007";
    public const string RootMismatch = "ZS1008";
    public const string SampleNotInSchema = "ZS1009";
    public const string NoInput = "ZS1010";
}
