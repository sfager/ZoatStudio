using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Mapping;
using ZoatStudio.Schema;

namespace ZoatStudio.AI.Tests;

/// <summary>The nested-restructure scenario: Customer to Person, as models and as an empty definition.</summary>
internal sealed class AnalyzerHarness
{
    public SchemaModel Source { get; }
    public SchemaModel Target { get; }
    public MappingDefinition Empty { get; }
    public MappingSerializer Serializer { get; } = new(new HandWrittenJsonSchemaValidator());
    public IMappingValidator Validator { get; } = new MappingValidator();

    public AnalyzerHarness()
    {
        Source = Analyze("source.xsd", "source.xml");
        Target = Analyze("target.xsd", "target.xml");
        var loaded = Serializer.Deserialize(Fixtures.Read("scenarios", "nested-restructure", "mapping.json"), "mapping.json");
        Empty = loaded.Definition! with { Rules = [], Unmapped = new UnmappedPaths([], []), Overrides = [] };
    }

    public MappingAnalyzer Analyzer(FakeChatClient client, IAiRunLog? log = null) => new(client, new HandWrittenJsonSchemaValidator(), Validator, log);

    public MappingAnalysisOptions Options(MappingDefinition? definition = null, bool shareSamples = true, params string[] hints) =>
        new(definition ?? Empty, hints, shareSamples);

    private static SchemaModel Analyze(string xsd, string xml)
    {
        var folder = Fixtures.Path("scenarios", "nested-restructure");
        var result = new SchemaAnalyzer().Analyze(new SchemaInput(
            [new SchemaSource(xsd, File.ReadAllText(Path.Combine(folder, xsd)), folder)],
            [new SchemaSource(xml, File.ReadAllText(Path.Combine(folder, xml)))],
            null));
        return result.Model!;
    }

    public static IEnumerable<MappingRule> All(IEnumerable<MappingRule> rules) =>
        rules.SelectMany(r => new[] { r }.Concat(All(r.Children ?? [])));

    public static MappingRule Find(MappingDefinition definition, string target) =>
        All(definition.Rules).Single(r => r.Target == target);
}
