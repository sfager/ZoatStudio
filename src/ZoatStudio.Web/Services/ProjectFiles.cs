using ZoatStudio.Core.Projects;
using ZoatStudio.Projects;

namespace ZoatStudio.Web.Services;

public sealed record ExplorerGroup(string Title, IReadOnlyList<ExplorerEntry> Entries);

/// <param name="Path">Relative to the project folder, forward slashes.</param>
/// <param name="Label">What the explorer shows.</param>
public sealed record ExplorerEntry(string Path, string Label);

/// <summary>What the project explorer lists: schemas, samples, mappings, test cases and generated XSLT, read from the project folder.</summary>
public static class ProjectFiles
{
    public static IReadOnlyList<ExplorerGroup> Build(ZoatStudioProject project) =>
    [
        .. BuildCore(project),
        .. (project.Manifest.Ejected is { Count: > 0 } ejected
            ? new[] { new ExplorerGroup("Ejected XSLT", [.. ejected.OrderBy(e => e.Key, StringComparer.Ordinal).Select(e => new ExplorerEntry(e.Value, e.Key))]) }
            : []),
    ];

    private static IReadOnlyList<ExplorerGroup> BuildCore(ZoatStudioProject project) =>
    [
        new("Schemas", Files(project, "schemas", "*.xsd")),
        new("Source samples", Files(project, "samples/source", "*.xml")),
        new("Target samples", Files(project, "samples/target", "*.xml")),
        new("Mappings", [.. project.Mappings.Select(m => new ExplorerEntry(m.RelativePath, m.Definition.Id))]),
        new("Test cases", [.. project.Mappings.SelectMany(m => ProjectStore.FindTestCases(project, m.Definition.Id)
            .Select(c => new ExplorerEntry(ProjectPaths.ToRelative(project.Folder, c.InputPath), $"{m.Definition.Id}/{c.Name}")))]),
        new("Generated XSLT", Files(project, "generated", "*.xslt")),
    ];

    private static IReadOnlyList<ExplorerEntry> Files(ZoatStudioProject project, string folder, string pattern)
    {
        if (!ProjectPaths.TryResolve(project.Folder, folder, out var full) || !Directory.Exists(full))
        {
            return [];
        }
        return [.. Directory.EnumerateFiles(full, pattern)
            .Select(f => ProjectPaths.ToRelative(project.Folder, f))
            .Order(StringComparer.Ordinal)
            .Select(relative => new ExplorerEntry(relative, relative[(folder.Length + 1)..]))];
    }
}
