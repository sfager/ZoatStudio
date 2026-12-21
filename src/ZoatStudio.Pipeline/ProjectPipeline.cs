using System.Text.Json;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Core.Schema;
using ZoatStudio.Engines;
using ZoatStudio.Generator;
using ZoatStudio.Mapping;
using ZoatStudio.Projects;
using ZoatStudio.Schema;

namespace ZoatStudio.Pipeline;

/// <summary>The result of analysing both documents of one mapping and generating its XSLT.</summary>
public sealed record MappingRun(
    LoadedMapping Mapping, SchemaModel? Source, SchemaModel? Target, GenerationResult? Generation, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors => Generation?.Xslt is null || Diagnostics.Any(d => d.Severity == Severity.Error);
}

/// <summary>One mapping generated and, when it succeeded, written to generated/&lt;id&gt;.xslt.</summary>
public sealed record MappingGeneration(MappingRun Run, string? WrittenPath);

/// <summary>One mapping generated, compiled and run against its test cases. <see cref="Result"/> is null when it never got that far.</summary>
public sealed record MappingTestRun(MappingRun Run, Diagnostic? EngineProblem, bool NoTestCases, XsltTestRun? Result)
{
    public string MappingId => Run.Mapping.Definition.Id;

    public bool Failed =>
        Run.Generation?.Xslt is null || EngineProblem is not null
        || Result is { Passed: false } || Result?.CompileDiagnostics.Any(d => d.Severity == Severity.Error) == true;
}

/// <summary>The steps behind generate and test. Hosts call these and decide how to show the diagnostics.</summary>
public static class ProjectPipeline
{
    public static MappingRun Generate(ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested)
    {
        var diagnostics = new List<Diagnostic>();
        var source = AnalyzeDocument(project, mapping.Definition.Source, "source", diagnostics);
        var target = AnalyzeDocument(project, mapping.Definition.Target, "target", diagnostics);
        if (source is null || target is null)
        {
            return new MappingRun(mapping, source, target, null, diagnostics);
        }

        var generator = new XsltGenerator(new MappingValidator());
        var generation = generator.Generate(mapping.Definition, source, target,
            new GenerationOptions(includeSuggested, Path.GetFileName(mapping.RelativePath)));
        diagnostics.AddRange(generation.Diagnostics.Select(d => d.Location?.File is null ? d with { Location = (d.Location ?? new DiagnosticLocation()) with { File = mapping.RelativePath } } : d));
        return new MappingRun(mapping, source, target, generation, diagnostics);
    }

    /// <summary>Generates one mapping and writes generated/&lt;id&gt;.xslt when there is output.</summary>
    public static async Task<MappingGeneration> GenerateAndWriteAsync(
        ProjectStore store, ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested, CancellationToken cancellationToken)
    {
        var run = Generate(project, mapping, includeSuggested);
        var written = run.Generation?.Xslt is { } xslt
            ? await store.WriteGeneratedAsync(project, mapping.Definition.Id, xslt, cancellationToken).ConfigureAwait(false)
            : null;
        return new MappingGeneration(run, written);
    }

    /// <summary>Generates one mapping, compiles it with the engine for its XSLT version and runs the test cases under tests/&lt;id&gt;/.</summary>
    public static async Task<MappingTestRun> TestMappingAsync(
        ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested, TimeSpan timeout, EngineRegistry registry, CancellationToken cancellationToken)
    {
        var run = Generate(project, mapping, includeSuggested);
        if (run.Generation?.Xslt is null)
        {
            return new MappingTestRun(run, null, false, null);
        }

        var version = mapping.Definition.Output.XsltVersion;
        project.Manifest.Engines.TryGetValue(version == XsltVersion.V1_0 ? "1.0" : "2.0", out var preferred);
        var (engine, problem) = registry.Resolve(version, preferred);
        if (engine is null)
        {
            return new MappingTestRun(run, problem, false, null);
        }

        var cases = ProjectStore.FindTestCases(project, mapping.Definition.Id);
        if (cases.Count == 0)
        {
            return new MappingTestRun(run, null, true, null);
        }

        var targetXsd = LoadTargetSchema(project, mapping, out var xsdFolder);
        var testCases = cases.Select(ToTestCase).ToList();
        var result = await new TestRunner(engine).RunAsync(run.Generation, testCases, new TestRunOptions(targetXsd, xsdFolder, timeout), cancellationToken).ConfigureAwait(false);
        return new MappingTestRun(run, null, false, result);
    }

    /// <summary>Analyses the schema and samples a mapping names for one side. Problems are added to <paramref name="diagnostics"/>; null means no usable model.</summary>
    public static SchemaModel? AnalyzeDocument(ZoatStudioProject project, DocumentSpec spec, string role, List<Diagnostic> diagnostics)
    {
        var schemas = new List<SchemaSource>();
        var samples = new List<SchemaSource>();
        foreach (var (relative, isSchema) in (spec.SchemaRef is null ? [] : new[] { (spec.SchemaRef, true) }).Concat(spec.SampleRefs.Select(r => (r, false))))
        {
            if (!ProjectPaths.TryResolve(project.Folder, relative, out var full) || !File.Exists(full))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, "ZS1001", $"The {role} file '{relative}' was not found inside the project.", new DiagnosticLocation(File: relative)));
                continue;
            }
            var source = new SchemaSource(Path.GetFileName(full), File.ReadAllText(full), isSchema ? Path.GetDirectoryName(full) : null);
            (isSchema ? schemas : samples).Add(source);
        }
        if (diagnostics.Any(d => d.Severity == Severity.Error))
        {
            return null;
        }
        // A blank root means "find it": used when suggesting the root element of a schema or sample the user just picked.
        var root = string.IsNullOrWhiteSpace(spec.Root) ? null : spec.Root.Contains(':') ? spec.Root[(spec.Root.IndexOf(':') + 1)..] : spec.Root;
        var result = new SchemaAnalyzer().Analyze(new SchemaInput(schemas, samples, schemas.Count > 0 ? root : null));
        diagnostics.AddRange(result.Diagnostics);
        return result.Model;
    }

    /// <summary>The root element name of the picked schema and samples, or null when it cannot be told (no files, several roots, a damaged file).</summary>
    public static string? SuggestRoot(ZoatStudioProject project, string? schemaRef, IReadOnlyList<string> sampleRefs)
    {
        var ignored = new List<Diagnostic>();
        return AnalyzeDocument(project, new DocumentSpec("", new Dictionary<string, string>(), schemaRef, sampleRefs), "document", ignored)?.Root.Name;
    }

    private static XsltTestCase ToTestCase(ProjectTestCase file) =>
        new(file.Name, File.ReadAllText(file.InputPath), file.ExpectedPath is null ? null : File.ReadAllText(file.ExpectedPath),
            file.ParametersPath is null ? null : JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(file.ParametersPath)));

    private static string? LoadTargetSchema(ZoatStudioProject project, LoadedMapping mapping, out string? folder)
    {
        folder = null;
        if (mapping.Definition.Target.SchemaRef is not { } relative || !ProjectPaths.TryResolve(project.Folder, relative, out var full) || !File.Exists(full))
        {
            return null;
        }
        folder = Path.GetDirectoryName(full);
        return File.ReadAllText(full);
    }
}
