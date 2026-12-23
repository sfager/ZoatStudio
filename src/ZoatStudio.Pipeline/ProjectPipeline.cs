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
        if (EjectedRun(project, mapping) is { } ejected)
        {
            return new MappingGeneration(ejected with { Generation = null }, null);   // never regenerated; the caller reports it
        }
        var run = Generate(project, mapping, includeSuggested);
        var written = run.Generation?.Xslt is { } xslt
            ? await store.WriteGeneratedAsync(project, mapping.Definition.Id, xslt, cancellationToken).ConfigureAwait(false)
            : null;
        return new MappingGeneration(run, written);
    }

    /// <summary>Generates one mapping, compiles it with the engine for its XSLT version and runs the test cases under tests/&lt;id&gt;/.</summary>
    public static Task<MappingTestRun> TestMappingAsync(
        ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested, TimeSpan timeout, EngineRegistry registry, CancellationToken cancellationToken) =>
        TestMappingAsync(project, mapping, includeSuggested, timeout, registry, null, cancellationToken);

    /// <summary>As above, running only the named test cases when <paramref name="onlyCases"/> is given (the UI's "run one").</summary>
    public static async Task<MappingTestRun> TestMappingAsync(
        ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested, TimeSpan timeout, EngineRegistry registry,
        IReadOnlyCollection<string>? onlyCases, CancellationToken cancellationToken)
    {
        var run = EjectedRun(project, mapping) ?? Generate(project, mapping, includeSuggested);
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

        var cases = ProjectStore.FindTestCases(project, mapping.Definition.Id)
            .Where(c => onlyCases is null || onlyCases.Contains(c.Name, StringComparer.Ordinal)).ToList();
        if (cases.Count == 0)
        {
            return new MappingTestRun(run, null, true, null);
        }

        var targetXsd = LoadTargetSchema(project, mapping, out var xsdFolder);
        var testCases = cases.Select(ToTestCase).ToList();
        var result = await new TestRunner(engine).RunAsync(run.Generation, testCases, new TestRunOptions(targetXsd, xsdFolder, timeout), cancellationToken).ConfigureAwait(false);
        return new MappingTestRun(run, null, false, result);
    }

    /// <summary>The project-relative path of a mapping's hand-maintained XSLT, or null when the mapping is not ejected.</summary>
    public static string? EjectedPath(ZoatStudioProject project, string mappingId) => project.Manifest.EjectedPath(mappingId);

    /// <summary>
    /// The "run" of an ejected mapping: its XSLT is the hand-maintained file, not generated, so there are no rule lines. Null when the
    /// mapping is not ejected. A missing or unreadable file gives ZS2062 and no XSLT.
    /// </summary>
    private static MappingRun? EjectedRun(ZoatStudioProject project, LoadedMapping mapping)
    {
        if (EjectedPath(project, mapping.Definition.Id) is not { } relative)
        {
            return null;
        }
        var diagnostics = new List<Diagnostic>
        {
            new(Severity.Info, ProjectDiagnosticCodes.Ejected,
                $"Mapping '{mapping.Definition.Id}' is ejected: its XSLT is {relative}, maintained by hand and never regenerated.", new DiagnosticLocation(File: relative)),
        };
        if (!ProjectPaths.TryResolve(project.Folder, relative, out var full) || !File.Exists(full))
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.EjectedFileProblem,
                $"The ejected XSLT '{relative}' of mapping '{mapping.Definition.Id}' was not found inside the project.", new DiagnosticLocation(File: relative)));
            return new MappingRun(mapping, null, null, null, diagnostics);
        }
        try
        {
            var generation = new GenerationResult(File.ReadAllText(full), [], new Dictionary<string, LineRange>());
            return new MappingRun(mapping, null, null, generation, diagnostics);
        }
        catch (IOException ex)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.EjectedFileProblem, $"The ejected XSLT '{relative}' could not be read: {ex.Message}", new DiagnosticLocation(File: relative)));
            return new MappingRun(mapping, null, null, null, diagnostics);
        }
    }

    /// <summary>The result of ejecting one mapping. <see cref="Project"/> is the project with the manifest updated and saved, or null when nothing was done.</summary>
    public sealed record EjectResult(ZoatStudioProject? Project, IReadOnlyList<Diagnostic> Diagnostics);

    /// <summary>
    /// Turns the mapping's current XSLT (overrides included) into a hand-maintained file, ejected/&lt;id&gt;.xslt, and records it in the
    /// manifest so the mapping is no longer regenerated. The project is saved, because the file and the manifest must agree.
    /// Refused, with nothing written, when the mapping is already ejected, does not generate, or the file already exists.
    /// </summary>
    public static async Task<EjectResult> EjectAsync(ProjectStore store, ZoatStudioProject project, LoadedMapping mapping, CancellationToken cancellationToken)
    {
        var id = mapping.Definition.Id;
        if (EjectedPath(project, id) is { } already)
        {
            return new EjectResult(null, [new Diagnostic(Severity.Error, ProjectDiagnosticCodes.EjectRefused, $"Mapping '{id}' is already ejected ({already}).")]);
        }
        var run = Generate(project, mapping, includeSuggested: false);
        if (run.Generation?.Xslt is not { } xslt || run.Diagnostics.Any(d => d.Severity == Severity.Error))
        {
            return new EjectResult(null,
            [
                new Diagnostic(Severity.Error, ProjectDiagnosticCodes.EjectRefused, $"Mapping '{id}' cannot be ejected until it generates without errors."),
                .. run.Diagnostics,
            ]);
        }

        var generatedNote = $" Generated by Zoat Studio from {Path.GetFileName(mapping.RelativePath)}. Edit the mapping or add an override instead of this file. ";
        xslt = xslt.Replace(generatedNote, $" Ejected from Zoat Studio mapping '{id}'. This file is maintained by hand; Zoat Studio no longer regenerates it. ", StringComparison.Ordinal);
        var relative = await store.WriteEjectedAsync(project, id, xslt, cancellationToken).ConfigureAwait(false);
        if (relative is null)
        {
            return new EjectResult(null,
                [new Diagnostic(Severity.Error, ProjectDiagnosticCodes.EjectedFileProblem, $"{ProjectStore.EjectedFolder}/{id}.xslt already exists, so nothing was ejected. Move or delete it, then try again.")]);
        }

        var ejected = new Dictionary<string, string>(project.Manifest.Ejected ?? new Dictionary<string, string>(), StringComparer.Ordinal) { [id] = relative };
        var updated = project with { Manifest = project.Manifest with { Ejected = ejected } };
        try
        {
            await store.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new EjectResult(null, [new Diagnostic(Severity.Error, ProjectDiagnosticCodes.SaveFailed, $"The XSLT was written to {relative}, but the project could not be saved: {ex.Message}")]);
        }
        return new EjectResult(updated, [new Diagnostic(Severity.Info, ProjectDiagnosticCodes.Ejected, $"Ejected '{id}' to {relative}. Zoat Studio no longer regenerates it.", new DiagnosticLocation(File: relative))]);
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
