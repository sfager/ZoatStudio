using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Engines;
using ZoatStudio.Generator;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Schema;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>Runs one fixture scenario through every stage: load, validate, generate, compile, run, schema-check, compare.</summary>
internal sealed record ScenarioRun(
    string Name,
    string Folder,
    MappingDefinition Definition,
    SchemaModel Source,
    SchemaModel Target,
    GenerationResult Generation)
{
    public static IEnumerable<string> Names() =>
        Directory.GetDirectories(Fixtures.Path("scenarios")).Select(Path.GetFileName).Where(n => n is not null).Select(n => n!).Order(StringComparer.Ordinal);

    public static ScenarioRun Load(string name, bool includeSuggested = false)
    {
        var folder = Fixtures.Path("scenarios", name);
        var serializer = new MappingSerializer(new JsonSchemaNetValidator());
        var loaded = serializer.Deserialize(File.ReadAllText(Path.Combine(folder, "mapping.json")), "mapping.json");
        Assert.That(loaded.Definition, Is.Not.Null, string.Join("; ", loaded.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
        var definition = loaded.Definition!;

        var source = Analyze(folder, definition.Source);
        var target = Analyze(folder, definition.Target);
        var generator = new XsltGenerator(new MappingValidator());
        var generation = generator.Generate(definition, source, target, new GenerationOptions(includeSuggested, "mapping.json"));
        return new ScenarioRun(name, folder, definition, source, target, generation);
    }

    public async Task<XsltTestRun> RunAsync(string inputFile = "source.xml", string? expectedFile = "expected-output.xml")
    {
        var cases = new List<XsltTestCase>
        {
            new(inputFile, File.ReadAllText(Path.Combine(Folder, inputFile)),
                expectedFile is null ? null : File.ReadAllText(Path.Combine(Folder, expectedFile)), Parameters()),
        };
        var targetXsd = Definition.Target.SchemaRef is { } xsd ? File.ReadAllText(Path.Combine(Folder, xsd)) : null;
        var runner = new TestRunner(new XslCompiledTransformEngine());
        return await runner.RunAsync(Generation, cases, new TestRunOptions(targetXsd, Folder), CancellationToken.None);
    }

    private IReadOnlyDictionary<string, string> Parameters()
    {
        var file = Path.Combine(Folder, "parameters.json");
        return File.Exists(file)
            ? System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file)) ?? []
            : new Dictionary<string, string>();
    }

    private static SchemaModel Analyze(string folder, DocumentSpec spec)
    {
        var schemas = spec.SchemaRef is null ? [] : new[] { Read(folder, spec.SchemaRef, withBase: true) };
        var samples = spec.SampleRefs.Select(r => Read(folder, r, withBase: false)).ToList();
        var result = new SchemaAnalyzer().Analyze(new SchemaInput(schemas, samples));
        Assert.That(result.Model, Is.Not.Null, string.Join("; ", result.Diagnostics.Select(d => $"{d.Code} {d.Message}")));
        return result.Model!;
    }

    private static SchemaSource Read(string folder, string file, bool withBase) =>
        new(Path.GetFileName(file), File.ReadAllText(Path.Combine(folder, file)), withBase ? folder : null);

    public string Describe() => string.Join("\n", Generation.Diagnostics.Select(d => $"{d.Severity} {d.Code}: {d.Message}"));
}
