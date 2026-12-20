namespace ZoatStudio.Core.Schema;

public enum SchemaNodeKind { Element, Attribute }

public enum SchemaOrigin { Xsd, Samples, XsdAndSamples, AiDraft }

public sealed record SchemaModel(
    SchemaNode Root,
    IReadOnlyDictionary<string, string> Namespaces,   // prefix -> URI, stable prefixes
    SchemaOrigin Origin);

public sealed record SchemaNode(
    string Name,
    string? NamespaceUri,
    string Path,                       // absolute, prefixed: /c:Customer/c:Address/c:City
    SchemaNodeKind Kind,
    string DataType,                   // xs:string, xs:int, ...; empty for elements that contain other nodes
    int MinOccurs,
    int? MaxOccurs,                    // null = unbounded
    bool IsChoice,
    bool IsRecursive,
    IReadOnlyList<string> SampleValues,
    SchemaFacets? Facets,
    string? Documentation,
    IReadOnlyList<SchemaNode> Children);

public sealed record SchemaFacets(
    IReadOnlyList<string> Enumeration,
    string? Pattern = null,
    int? Length = null,
    int? MinLength = null,
    int? MaxLength = null,
    string? MinInclusive = null,
    string? MaxInclusive = null,
    string? MinExclusive = null,
    string? MaxExclusive = null);
