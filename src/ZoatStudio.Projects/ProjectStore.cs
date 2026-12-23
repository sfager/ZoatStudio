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

    /// <summary>
    /// Schema violations in the mappings, which would make the saved files unreadable. Semantic problems (a path that does not exist)
    /// are not checked here: work in progress can be saved.
    /// </summary>
    public IReadOnlyList<Diagnostic> CheckBeforeSave(ZoatStudioProject project) =>
        [.. project.Mappings.SelectMany(m => serializer.CheckSchema(m.Definition, m.RelativePath))];

    /// <exception cref="InvalidOperationException">A mapping does not pass <see cref="CheckBeforeSave"/>; nothing is written.</exception>
    public async Task SaveAsync(ZoatStudioProject project, CancellationToken cancellationToken)
    {
        if (CheckBeforeSave(project) is { Count: > 0 } violations)
        {
            throw new InvalidOperationException($"Not saved: {violations[0].Location?.File}: {violations[0].Message}");
        }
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

    /// <summary>
    /// Creates a new project: the manifest, the folder layout and a .gitignore for generated/ and .zoatstudio/. An existing folder
    /// is fine (the project is added to it) unless it already holds a manifest.
    /// </summary>
    public async Task<ProjectResult> CreateAsync(string folder, string name, CancellationToken cancellationToken)
    {
        var fileStem = ManifestStem(name);
        if (fileStem.Length == 0 || string.IsNullOrWhiteSpace(folder))
        {
            return Failed(ProjectDiagnosticCodes.InvalidProjectName, "A project needs a folder and a name that has letters or digits.");
        }
        var full = Path.GetFullPath(folder);
        if (File.Exists(full))
        {
            return Failed(ProjectDiagnosticCodes.InvalidProjectName, $"'{folder}' is a file, not a folder.");
        }
        if (Directory.Exists(full) && Directory.GetFiles(full, "*.zoatstudio.json").Length > 0)
        {
            return Failed(ProjectDiagnosticCodes.ProjectExists, $"'{folder}' already contains a project.");
        }

        foreach (var sub in new[] { "schemas", "samples/source", "samples/target", "mappings", "tests" })
        {
            Directory.CreateDirectory(Path.Combine(full, sub.Replace('/', Path.DirectorySeparatorChar)));
        }
        var ignore = Path.Combine(full, ".gitignore");
        if (!File.Exists(ignore))
        {
            await WriteAtomicAsync(ignore, "generated/\n.zoatstudio/\n", cancellationToken).ConfigureAwait(false);
        }

        var manifest = new ProjectManifest(
            ProjectManifest.CurrentFormatVersion, name.Trim(), [],
            new Dictionary<string, string> { ["1.0"] = "xslcompiledtransform", ["2.0"] = "xmlzoat" }, new AiSettings());
        var project = new ZoatStudioProject(full, Path.Combine(full, fileStem + ".zoatstudio.json"), manifest, []);
        await SaveAsync(project, cancellationToken).ConfigureAwait(false);
        return new ProjectResult(project, []);
    }

    /// <summary>
    /// Adds an uploaded file to schemas/ or samples/. The name is reduced to a plain file name and the extension must match the
    /// kind (.xsd or .xml). An existing file is refused unless <paramref name="overwrite"/> is set.
    /// </summary>
    public async Task<(string? RelativePath, Diagnostic? Problem)> AddFileAsync(
        ZoatStudioProject project, ProjectFileKind kind, string fileName, string content, bool overwrite, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(fileName.Replace('\\', '/'));
        var extension = kind == ProjectFileKind.Schema ? ".xsd" : ".xml";
        if (name.Length == 0 || name.StartsWith('.') || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || !name.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.FileNotAccepted,
                $"'{fileName}' cannot be added: use a plain file name ending in {extension}."));
        }
        var folder = kind switch
        {
            ProjectFileKind.Schema => "schemas",
            ProjectFileKind.SourceSample => "samples/source",
            _ => "samples/target",
        };
        var relative = $"{folder}/{name}";
        if (!ProjectPaths.TryResolve(project.Folder, relative, out var full))
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.PathOutsideProject, $"'{relative}' is outside the project folder."));
        }
        if (File.Exists(full) && !overwrite)
        {
            return (null, new Diagnostic(Severity.Error, ProjectDiagnosticCodes.FileExists, $"'{relative}' already exists in the project."));
        }
        await WriteAtomicAsync(full, content, cancellationToken).ConfigureAwait(false);
        return (relative, null);
    }

    /// <summary>Writes generated/&lt;mapping id&gt;.xslt, replacing the previous file.</summary>
    public async Task<string> WriteGeneratedAsync(ZoatStudioProject project, string mappingId, string xslt, CancellationToken cancellationToken)
    {
        var path = Path.Combine(project.Folder, "generated", mappingId + ".xslt");
        await WriteAtomicAsync(path, xslt, cancellationToken).ConfigureAwait(false);
        return path;
    }

    /// <summary>The folder for hand-maintained XSLT of ejected mappings.</summary>
    public const string EjectedFolder = "ejected";

    /// <summary>Writes ejected/&lt;mapping id&gt;.xslt. Returns its project-relative path, or null when a file is already there (it is never replaced).</summary>
    public async Task<string?> WriteEjectedAsync(ZoatStudioProject project, string mappingId, string xslt, CancellationToken cancellationToken)
    {
        var relative = EjectedFolder + "/" + mappingId + ".xslt";
        if (!ProjectPaths.TryResolve(project.Folder, relative, out var path) || File.Exists(path))
        {
            return null;
        }
        await WriteAtomicAsync(path, xslt, cancellationToken).ConfigureAwait(false);
        return relative;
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

    private static ProjectResult Failed(string code, string message) =>
        new(null, [new Diagnostic(Severity.Error, code, message)]);

    /// <summary>"Customer integration" becomes "CustomerIntegration": words joined, anything but letters, digits, '.', '-' and '_' removed.</summary>
    internal static string ManifestStem(string name) =>
        string.Concat(name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(word => new string(word.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray()))
            .Select(word => word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..])).TrimStart('.');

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
