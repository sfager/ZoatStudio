using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema;

/// <summary>Chooses between XSD, samples, or both, and returns one model with diagnostics.</summary>
public sealed class SchemaAnalyzer : ISchemaAnalyzer
{
    public Task<SchemaResult> AnalyzeAsync(SchemaInput input, CancellationToken cancellationToken) =>
        Task.FromResult(Analyze(input));

    public SchemaResult Analyze(SchemaInput input)
    {
        if (input.SchemaFiles.Count == 0 && input.Samples.Count == 0)
        {
            return new SchemaResult(null, [new Diagnostic(Severity.Error, DiagnosticCodes.NoInput, "Give at least one XSD or sample XML file.")]);
        }

        var diagnostics = new List<Diagnostic>();
        SchemaModel? xsd = null;
        if (input.SchemaFiles.Count > 0)
        {
            var result = new XsdSchemaReader().Read(input.SchemaFiles, input.RootElement, input.MaxCharactersInDocument);
            diagnostics.AddRange(result.Diagnostics);
            xsd = result.Model;
            if (xsd is null)
            {
                return new SchemaResult(null, diagnostics);
            }
        }

        SchemaModel? samples = null;
        if (input.Samples.Count > 0)
        {
            var result = new SampleSchemaInferrer().Infer(input.Samples, input.MaxCharactersInDocument);
            diagnostics.AddRange(result.Diagnostics);
            samples = result.Model;
        }

        if (xsd is not null && samples is not null)
        {
            var merged = new SchemaModelMerger().Merge(xsd, samples);
            diagnostics.AddRange(merged.Diagnostics);
            return new SchemaResult(merged.Model, diagnostics);
        }
        return new SchemaResult(xsd ?? samples, diagnostics);
    }
}
