using System.Text.RegularExpressions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;

namespace ZoatStudio.Projects;

/// <summary>Changes to a project in memory. Nothing is written until <see cref="ProjectStore.SaveAsync"/>.</summary>
public static partial class ProjectEditor
{
    public const string RootRuleId = "r-root";

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9._-]*$")]
    private static partial Regex MappingIdPattern();

    /// <summary>
    /// A new mapping that already holds its root container (context = the source root), so it does not open with a ZS2016 error.
    /// </summary>
    public static MappingDefinition NewMapping(string id, string name, DocumentSpec source, DocumentSpec target) => new(
        MappingDefinition.CurrentFormatVersion, id, name, source, target, new OutputOptions(),
        [new MappingRule(RootRuleId, target.Root, RuleNode.Container, Context: "/" + source.Root, Children: [])],
        [], [], new UnmappedPaths([], []), []);

    /// <summary>Adds a mapping to the project as mappings/&lt;id&gt;.mapping.json. The id must be a valid name and unused.</summary>
    public static (ZoatStudioProject? Project, Diagnostic? Problem) AddMapping(ZoatStudioProject project, MappingDefinition definition)
    {
        if (!MappingIdPattern().IsMatch(definition.Id))
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.InvalidMappingId,
                $"The mapping id '{definition.Id}' must start with a letter or underscore and use only letters, digits, '.', '-' and '_'."));
        }
        if (string.IsNullOrWhiteSpace(definition.Source.Root) || string.IsNullOrWhiteSpace(definition.Target.Root))
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.InvalidMappingRoot,
                "A mapping needs the name of its source root element and of its target root element. Pick a schema, or type the names."));
        }
        foreach (var (side, spec) in new[] { ("source", definition.Source), ("target", definition.Target) })
        {
            if (string.IsNullOrWhiteSpace(spec.SchemaRef) && spec.SampleRefs.Count == 0)
            {
                return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.NoMappingDocuments,
                    $"The {side} of a mapping needs a schema (XSD) or at least one sample XML file. Upload one on the Project tab, then pick it here."));
            }
        }
        if (project.Mappings.Any(m => string.Equals(m.Definition.Id, definition.Id, StringComparison.Ordinal)))
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.InvalidMappingId, $"The project already has a mapping with id '{definition.Id}'."));
        }
        var relative = $"mappings/{definition.Id}.mapping.json";
        return (project with
        {
            Manifest = project.Manifest with { Mappings = [.. project.Manifest.Mappings, relative] },
            Mappings = [.. project.Mappings, new LoadedMapping(relative, definition)],
        }, null);
    }

    /// <summary>Replaces the definition of one mapping, found by its id.</summary>
    public static ZoatStudioProject WithDefinition(ZoatStudioProject project, string mappingId, MappingDefinition definition) =>
        project with { Mappings = [.. project.Mappings.Select(m => m.Definition.Id == mappingId ? m with { Definition = definition } : m)] };
}
