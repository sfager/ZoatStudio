namespace ZoatStudio.Engines;

/// <summary>ZS4xxx codes. Keep in step with docs/diagnostics.md.</summary>
public static class EngineDiagnosticCodes
{
    public const string NoEngine = "ZS4001";
    public const string CompileError = "ZS4002";
    public const string RuntimeError = "ZS4003";
    public const string Timeout = "ZS4004";
    public const string OutputSchemaViolation = "ZS4005";
    public const string OutputDiffers = "ZS4006";
    public const string InputNotReadable = "ZS4007";
    public const string TargetSchemaNotLoadable = "ZS4008";
    public const string ExpectedNotReadable = "ZS4009";
    public const string OutputNotXml = "ZS4010";
}
