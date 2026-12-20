namespace ZoatStudio.Core.Diagnostics;

public enum Severity { Info, Warning, Error }

/// <summary>A problem a user can fix. Codes: ZS1xxx schema, ZS2xxx mapping, ZS3xxx generator, ZS4xxx engine, ZS5xxx AI.</summary>
public sealed record Diagnostic(
    Severity Severity,
    string Code,
    string Message,
    DiagnosticLocation? Location = null);

public sealed record DiagnosticLocation(
    string? File = null,
    int? Line = null,
    int? Column = null,
    string? RuleId = null,
    string? Path = null);
