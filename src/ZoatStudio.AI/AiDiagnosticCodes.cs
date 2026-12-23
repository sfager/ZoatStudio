namespace ZoatStudio.AI;

/// <summary>AI diagnostics (ZS5xxx). Keep in step with docs/diagnostics.md.</summary>
public static class AiDiagnosticCodes
{
    public const string UnusableReply = "ZS5001";
    public const string ProviderFailed = "ZS5002";
    public const string UnknownProfile = "ZS5003";
    public const string UnusableDraft = "ZS5004";
    public const string PathNotFound = "ZS5010";
    public const string UnknownFunction = "ZS5011";
    public const string BadExpression = "ZS5012";
    public const string RuleDropped = "ZS5013";
    public const string LargeSchema = "ZS5020";
    public const string ClientUnavailable = "ZS5021";
    public const string SplitAnalysis = "ZS5022";
}
