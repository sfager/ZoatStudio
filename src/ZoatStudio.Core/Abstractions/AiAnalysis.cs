using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Core.Abstractions;

/// <summary>
/// What the analyzer needs besides the two schema models. <paramref name="Definition"/> is the existing mapping: its source and
/// target documents, namespaces, parameters, lookup tables and rules. Approved and user rules are kept as they are.
/// </summary>
public sealed record MappingAnalysisOptions(
    MappingDefinition Definition,
    IReadOnlyList<string> Hints,
    bool ShareSampleValues = true);

/// <summary>
/// The result of one analysis. <paramref name="Definition"/> is the existing definition merged with the model's suggestions, or
/// null when the model gave nothing usable (see the diagnostics). <paramref name="Questions"/> are for the user to answer and
/// feed back as hints; they are not written into the definition.
/// </summary>
public sealed record MappingAnalysis(
    MappingDefinition? Definition,
    IReadOnlyList<string> Questions,
    IReadOnlyList<Diagnostic> Diagnostics,
    string PromptVersion);

public interface IXmlMappingAnalyzer
{
    Task<MappingAnalysis> AnalyzeAsync(
        SchemaModel source, SchemaModel target, MappingAnalysisOptions options, CancellationToken cancellationToken);
}

/// <summary>
/// A draft target built from a plain-language description. <paramref name="Xml"/> is a sample document for the user to review
/// and edit; <paramref name="Model"/> is that sample analyzed (origin AiDraft). Both are null when the model gave nothing usable.
/// </summary>
public sealed record SchemaDraft(string? Xml, SchemaModel? Model, IReadOnlyList<Diagnostic> Diagnostics, string PromptVersion);

public interface ITargetSchemaDrafter
{
    Task<SchemaDraft> DraftAsync(string description, SchemaModel? source, CancellationToken cancellationToken);
}
