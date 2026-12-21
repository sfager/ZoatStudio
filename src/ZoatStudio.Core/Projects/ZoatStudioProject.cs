using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Core.Projects;

public sealed record AiSettings(string Profile = "default", bool ShareSampleValues = true);

/// <summary>The project manifest (*.zoatstudio.json). All paths are relative to the project folder and use "/".</summary>
public sealed record ProjectManifest(
    string FormatVersion,
    string Name,
    IReadOnlyList<string> Mappings,
    IReadOnlyDictionary<string, string> Engines,
    AiSettings Ai)
{
    public const string CurrentFormatVersion = "1.0";
}

public sealed record LoadedMapping(string RelativePath, MappingDefinition Definition);

public sealed record ZoatStudioProject(string Folder, string ManifestFile, ProjectManifest Manifest, IReadOnlyList<LoadedMapping> Mappings);

public sealed record ProjectResult(ZoatStudioProject? Project, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool Succeeded => Project is not null && Diagnostics.All(d => d.Severity != Severity.Error);
}

/// <summary>A test case found by convention under <c>tests/&lt;mapping id&gt;/</c>: case-NN.input.xml, with optional .expected.xml and .parameters.json.</summary>
public sealed record ProjectTestCase(string Name, string InputPath, string? ExpectedPath, string? ParametersPath);

/// <summary>Where an uploaded file goes in a project folder.</summary>
public enum ProjectFileKind { Schema, SourceSample, TargetSample }
