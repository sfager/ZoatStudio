using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Core.Abstractions;

public sealed record GenerationOptions(bool IncludeSuggested = false, string? MappingFileName = null);

/// <summary>First and last line (1-based, inclusive) that a rule occupies in the generated XSLT.</summary>
public readonly record struct LineRange(int Start, int End)
{
    public bool Contains(int line) => line >= Start && line <= End;
    public int Length => End - Start + 1;
}

/// <summary>XSLT text (null when generation was stopped by errors), diagnostics, and a map from rule id to its lines.</summary>
public sealed record GenerationResult(
    string? Xslt,
    IReadOnlyList<Diagnostic> Diagnostics,
    IReadOnlyDictionary<string, LineRange> RuleLines)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);

    /// <summary>The rule whose generated lines contain <paramref name="line"/>; the smallest enclosing range wins, then the rule id. Null when no rule does.</summary>
    public string? RuleAtLine(int line) =>
        RuleLines.Where(r => r.Value.Contains(line)).OrderBy(r => r.Value.Length).ThenBy(r => r.Key, StringComparer.Ordinal)
            .Select(r => r.Key).FirstOrDefault();
}

public interface IMappingValidator
{
    IReadOnlyList<Diagnostic> Validate(MappingDefinition definition, SchemaModel source, SchemaModel target);
}

public interface IXsltGenerator
{
    /// <summary>Validates, then writes XSLT. Source and target models are needed for validation and for optional-node checks.</summary>
    GenerationResult Generate(MappingDefinition definition, SchemaModel source, SchemaModel target, GenerationOptions options);
}
