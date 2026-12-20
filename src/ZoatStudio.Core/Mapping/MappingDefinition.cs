using System.Text.Json.Serialization;

namespace ZoatStudio.Core.Mapping;

public sealed record MappingDefinition(
    string FormatVersion,
    string Id,
    string Name,
    DocumentSpec Source,
    DocumentSpec Target,
    OutputOptions Output,
    IReadOnlyList<MappingRule> Rules,
    IReadOnlyList<StylesheetParameter> Parameters,
    IReadOnlyList<LookupTable> LookupTables,
    UnmappedPaths Unmapped,
    IReadOnlyList<XsltOverride> Overrides)
{
    public const string CurrentFormatVersion = "1.0";
}

public sealed record DocumentSpec(
    string Root,
    IReadOnlyDictionary<string, string> Namespaces,
    string? SchemaRef,
    IReadOnlyList<string> SampleRefs);

public sealed record OutputOptions(
    XsltVersion XsltVersion = XsltVersion.V1_0,
    bool Indent = true,
    string Encoding = "UTF-8",
    bool TraceComments = true);

[JsonConverter(typeof(XsltVersionConverter))]
public enum XsltVersion { V1_0, V2_0 }

public enum RuleNode { Element, Attribute, Container, Repeat }

public enum RuleStatus { Suggested, Approved, Rejected }

public enum RuleOrigin { Ai, User }

public enum SortOrder { Asc, Desc }

public enum SortDataType { Text, Number }

/// <summary>
/// One rule. <paramref name="Status"/> and <paramref name="Origin"/> may be left out of the file; they then default to
/// approved and user (ADR 0005).
/// </summary>
public sealed record MappingRule(
    string Id,
    string Target,
    RuleNode Node,
    RuleStatus Status = RuleStatus.Approved,
    RuleOrigin Origin = RuleOrigin.User,
    ValueExpr? Value = null,
    string? Context = null,
    string? ForEach = null,
    IReadOnlyList<SortKey>? Sort = null,
    string? EmitWhen = null,
    IReadOnlyList<MappingRule>? Children = null,
    double? Confidence = null,
    string? Rationale = null,
    string? Notes = null);

public sealed record SortKey(string By, SortOrder Order = SortOrder.Asc, SortDataType DataType = SortDataType.Text);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PathExpr), "path")]
[JsonDerivedType(typeof(ConstExpr), "const")]
[JsonDerivedType(typeof(ParamExpr), "param")]
[JsonDerivedType(typeof(ConcatExpr), "concat")]
[JsonDerivedType(typeof(FuncExpr), "func")]
[JsonDerivedType(typeof(LookupExpr), "lookup")]
[JsonDerivedType(typeof(ChooseExpr), "choose")]
[JsonDerivedType(typeof(XPathExpr), "xpath")]
public abstract record ValueExpr;

public sealed record PathExpr(string Path) : ValueExpr;
public sealed record ConstExpr(string Value) : ValueExpr;
public sealed record ParamExpr(string Name) : ValueExpr;
public sealed record ConcatExpr(IReadOnlyList<ValueExpr> Parts, string Separator = "", bool SkipEmpty = false) : ValueExpr;
public sealed record FuncExpr(string Name, IReadOnlyList<ValueExpr> Args) : ValueExpr;
public sealed record LookupExpr(string Table, ValueExpr Key, string? Default = null) : ValueExpr;
public sealed record ChooseExpr(IReadOnlyList<WhenBranch> When, ValueExpr? Otherwise = null) : ValueExpr;
public sealed record WhenBranch(string Test, ValueExpr Value);
public sealed record XPathExpr(string Expression) : ValueExpr;

public sealed record StylesheetParameter(string Name, string Type, string? Default = null);

public sealed record LookupTable(string Name, IReadOnlyDictionary<string, string> Entries, string? Default = null);

public sealed record UnmappedPaths(IReadOnlyList<string> Source, IReadOnlyList<string> Target);

public sealed record XsltOverride(string RuleId, string Xslt, DateTimeOffset? UpdatedAt = null);
