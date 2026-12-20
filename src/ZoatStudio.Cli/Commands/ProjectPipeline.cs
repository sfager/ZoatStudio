using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Core.Schema;
using ZoatStudio.Generator;
using ZoatStudio.Mapping;
using ZoatStudio.Projects;
using ZoatStudio.Schema;

namespace ZoatStudio.Cli.Commands;

/// <summary>Pipeline stage 1 and generation for one mapping: analyse both documents, validate, generate.</summary>
internal sealed record MappingRun(LoadedMapping Mapping, SchemaModel? Source, SchemaModel? Target, GenerationResult? Generation, IReadOnlyList<Diagnostic> Diagnostics);

internal static class ProjectPipeline
{
    public static async Task<(ProjectStore Store, ZoatStudioProject? Project, int ExitCode)> OpenAsync(
        string path, TextWriter error, CancellationToken cancellationToken)
    {
        var serializer = Services.CreateSerializer(error);
        if (serializer is null)
        {
            return (null!, null, 2);
        }
        var store = new ProjectStore(serializer);
        var opened = await store.OpenAsync(path, cancellationToken).ConfigureAwait(false);
        foreach (var diagnostic in opened.Diagnostics)
        {
            error.WriteLine(DiagnosticFormat.Format(diagnostic));
        }
        return (store, opened.Succeeded ? opened.Project : null, opened.Succeeded ? 0 : 1);
    }

    public static MappingRun Generate(ZoatStudioProject project, LoadedMapping mapping, bool includeSuggested)
    {
        var diagnostics = new List<Diagnostic>();
        var source = Analyze(project, mapping.Definition.Source, "source", diagnostics);
        var target = Analyze(project, mapping.Definition.Target, "target", diagnostics);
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

    internal static SchemaModel? Analyze(ZoatStudioProject project, DocumentSpec spec, string role, List<Diagnostic> diagnostics)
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
        if (diagnostics.Any(d => d.Severity == Severity.Error) )
        {
            return null;
        }
        var root = spec.Root.Contains(':') ? spec.Root[(spec.Root.IndexOf(':') + 1)..] : spec.Root;
        var result = new SchemaAnalyzer().Analyze(new SchemaInput(schemas, samples, schemas.Count > 0 ? root : null));
        diagnostics.AddRange(result.Diagnostics);
        return result.Model;
    }
}

internal static class DiagnosticFormat
{
    public static string Format(Diagnostic diagnostic)
    {
        var location = diagnostic.Location;
        var where = location switch
        {
            { File: { } file, Line: { } line } => $"{file}({line}): ",
            { File: { } file } => $"{file}: ",
            _ => "",
        };
        var rule = location?.RuleId is { } id ? $" [rule {id}]" : "";
        return $"{where}{diagnostic.Severity.ToString().ToLowerInvariant()} {diagnostic.Code}: {diagnostic.Message}{rule}";
    }
}
