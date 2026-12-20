using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema;

/// <summary>Combines an XSD model with a sample model. The XSD decides structure and types; samples only add sample values.</summary>
public sealed class SchemaModelMerger
{
    public SchemaResult Merge(SchemaModel xsd, SchemaModel samples)
    {
        var diagnostics = new List<Diagnostic>();
        if (!Matches(xsd.Root, samples.Root))
        {
            diagnostics.Add(new Diagnostic(Severity.Warning, DiagnosticCodes.RootMismatch,
                $"The samples have root '{samples.Root.Name}' but the schema root is '{xsd.Root.Name}'. Sample values were ignored.",
                new DiagnosticLocation(Path: samples.Root.Path)));
            return new SchemaResult(xsd, diagnostics);
        }

        var merged = Merge(xsd.Root, samples.Root, diagnostics);
        return new SchemaResult(new SchemaModel(merged, xsd.Namespaces, SchemaOrigin.XsdAndSamples), diagnostics);
    }

    private static SchemaNode Merge(SchemaNode schemaNode, SchemaNode sampleNode, List<Diagnostic> diagnostics)
    {
        var children = new List<SchemaNode>(schemaNode.Children.Count);
        foreach (var child in schemaNode.Children)
        {
            var match = sampleNode.Children.FirstOrDefault(s => Matches(child, s));
            children.Add(match is null ? child : Merge(child, match, diagnostics));
        }

        if (!schemaNode.IsRecursive && !schemaNode.Children.Any(c => c.Name == "*"))
        {
            foreach (var sampleChild in sampleNode.Children)
            {
                if (!schemaNode.Children.Any(c => Matches(c, sampleChild)))
                {
                    diagnostics.Add(new Diagnostic(Severity.Warning, DiagnosticCodes.SampleNotInSchema,
                        $"{sampleChild.Path} appears in the samples but not in the schema; it was ignored.",
                        new DiagnosticLocation(Path: sampleChild.Path)));
                }
            }
        }

        return schemaNode with
        {
            SampleValues = schemaNode.SampleValues.Count > 0 ? schemaNode.SampleValues : sampleNode.SampleValues,
            Children = children,
        };
    }

    private static bool Matches(SchemaNode a, SchemaNode b) =>
        a.Kind == b.Kind && a.Name == b.Name && (a.NamespaceUri ?? "") == (b.NamespaceUri ?? "");
}
