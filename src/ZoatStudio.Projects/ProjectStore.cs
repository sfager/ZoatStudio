using System.Text.Json;
using System.Text.Json.Serialization;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Projects;
using ZoatStudio.Mapping;

namespace ZoatStudio.Projects;

/// <summary>Reads and writes a project folder: the manifest, its mapping files, generated XSLT and test cases.</summary>
public sealed class ProjectStore(MappingSerializer serializer) : IProjectStore
{
    private static readonly JsonSerializerOptions ManifestJson = CreateManifestOptions();

    public async Task<ProjectResult> OpenAsync(string folder, CancellationToken cancellationToken)
    {
        var diagnostics = new List<Diagnostic>();
        var manifestFile = FindManifest(folder, diagnostics);
        if (manifestFile is null)
        {
            return new ProjectResult(null, diagnostics);
        }
        var projectFolder = Path.GetDirectoryName(manifestFile)!;

        ProjectManifest? manifest;
        try
        {
            var text = await File.ReadAllTextAsync(manifestFile, cancellationToken).ConfigureAwait(false);
            manifest = JsonSerializer.Deserialize<ProjectManifest>(text, ManifestJson);
        }
        catch (JsonException ex)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestUnreadable,
                $"The manifest could not be read: {ex.Message}", new DiagnosticLocation(File: Path.GetFileName(manifestFile))));
            return new ProjectResult(null, diagnostics);
        }
        if (manifest is null)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestUnreadable, "The manifest is empty.",
                new DiagnosticLocation(File: Path.GetFileName(manifestFile))));
            return new ProjectResult(null, diagnostics);
        }
        manifest = manifest with { Mappings = manifest.Mappings ?? [], Engines = manifest.Engines ?? new Dictionary<string, string>(), Ai = manifest.Ai ?? new AiSettings() };
        if (manifest.FormatVersion != ProjectManifest.CurrentFormatVersion)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.UnsupportedManifestVersion,
                $"Project format version '{manifest.FormatVersion}' is not supported; this version reads '{ProjectManifest.CurrentFormatVersion}'.",
                new DiagnosticLocation(File: Path.GetFileName(manifestFile))));
            return new ProjectResult(null, diagnostics);
        }

        var mappings = new List<LoadedMapping>();
        foreach (var relative in manifest.Mappings)
        {
            if (!ProjectPaths.TryResolve(projectFolder, relative, out var path))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.PathOutsideProject,
                    $"Mapping path '{relative}' is outside the project folder.", new DiagnosticLocation(File: relative)));
                continue;
            }
            if (!File.Exists(path))
            {
                diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.MappingFileMissing,
                    $"Mapping file '{relative}' does not exist.", new DiagnosticLocation(File: relative)));
                continue;
            }
            var loaded = serializer.Deserialize(await File.ReadAllTextAsync(path, cancellationToken).ConfigureAwait(false), relative);
            diagnostics.AddRange(loaded.Diagnostics);
            if (loaded.Definition is not null)
            {
                mappings.Add(new LoadedMapping(relative, loaded.Definition));
            }
        }

        return new ProjectResult(new ZoatStudioProject(projectFolder, manifestFile, manifest, mappings), diagnostics);
    }

    public async Task SaveAsync(ZoatStudioProject project, CancellationToken cancellationToken)
    {
        await WriteAtomicAsync(project.ManifestFile, JsonSerializer.Serialize(project.Manifest, ManifestJson) + "\n", cancellationToken).ConfigureAwait(false);
        foreach (var mapping in project.Mappings)
        {
            if (!ProjectPaths.TryResolve(project.Folder, mapping.RelativePath, out var path))
            {
                throw new InvalidOperationException($"Mapping path '{mapping.RelativePath}' is outside the project folder.");
            }
            await WriteAtomicAsync(path, serializer.Serialize(mapping.Definition), cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Writes generated/&lt;mapping id&gt;.xslt, replacing the previous file.</summary>
    public async Task<string> WriteGeneratedAsync(ZoatStudioProject project, string mappingId, string xslt, CancellationToken cancellationToken)
    {
        var path = Path.Combine(project.Folder, "generated", mappingId + ".xslt");
        await WriteAtomicAsync(path, xslt, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>Finds the project's test cases for one mapping under tests/&lt;mapping id&gt;/, in name order.</summary>
    public static IReadOnlyList<ProjectTestCase> FindTestCases(ZoatStudioProject project, string mappingId)
    {
        var folder = Path.Combine(project.Folder, "tests", mappingId);
        if (!Directory.Exists(folder))
        {
            return [];
        }
        const string inputSuffix = ".input.xml";
        return Directory.GetFiles(folder, "*" + inputSuffix)
            .OrderBy(f => f, StringComparer.Ordinal)
            .Select(input =>
            {
                var stem = input[..^inputSuffix.Length];
                var expected = stem + ".expected.xml";
                var parameters = stem + ".parameters.json";
                return new ProjectTestCase(Path.GetFileName(stem), input, File.Exists(expected) ? expected : null, File.Exists(parameters) ? parameters : null);
            })
            .ToList();
    }

    private static string? FindManifest(string path, List<Diagnostic> diagnostics)
    {
        if (File.Exists(path))
        {
            return Path.GetFullPath(path);
        }
        if (!Directory.Exists(path))
        {
            diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestMissing, $"'{path}' is not a project folder or manifest file."));
            return null;
        }
        var manifests = Directory.GetFiles(path, "*.zoatstudio.json");
        switch (manifests.Length)
        {
            case 1:
                return Path.GetFullPath(manifests[0]);
            case 0:
                diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestMissing, $"No *.zoatstudio.json manifest found in '{path}'."));
                return null;
            default:
                diagnostics.Add(new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestAmbiguous,
                    $"More than one manifest in '{path}': {string.Join(", ", manifests.Select(Path.GetFileName).Order(StringComparer.Ordinal))}."));
                return null;
        }
    }

    /// <summary>Writes to a temporary file in the same folder, then moves it over the target, so a crash never leaves half a file.</summary>
    private static async Task WriteAtomicAsync(string path, string text, CancellationToken cancellationToken)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, text, new System.Text.UTF8Encoding(false), cancellationToken).ConfigureAwait(false);
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    private static JsonSerializerOptions CreateManifestOptions() => new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        WriteIndented = true,
        IndentSize = 2,
        NewLine = "\n",
    };
}
