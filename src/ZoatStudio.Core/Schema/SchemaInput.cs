using ZoatStudio.Core.Diagnostics;

namespace ZoatStudio.Core.Schema;

/// <summary>One document given to the analyzer. <paramref name="BaseDirectory"/> limits where xs:import and xs:include may read from.</summary>
public sealed record SchemaSource(string Name, string Content, string? BaseDirectory = null);

public sealed record SchemaInput(
    IReadOnlyList<SchemaSource> SchemaFiles,
    IReadOnlyList<SchemaSource> Samples,
    string? RootElement = null,
    long MaxCharactersInDocument = SchemaInput.DefaultMaxCharacters)
{
    public const long DefaultMaxCharacters = 100_000_000;
}

public sealed record SchemaResult(SchemaModel? Model, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors => Diagnostics.Any(d => d.Severity == Severity.Error);
}
