using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Engines;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Web.Services;

/// <summary>
/// What the open browser tab is working on: the project, whether it has unsaved changes, the diagnostics from the last open,
/// generate or test run, and what the user has selected. One per circuit. Components subscribe to <see cref="Changed"/>.
/// The class holds no mapping logic; it calls the services and keeps their results.
/// </summary>
public sealed class WorkspaceState(ProjectStore store, RecentProjects recent) : IDisposable
{
    private CancellationTokenSource? _operation;

    public ZoatStudioProject? Project { get; private set; }
    public bool IsDirty { get; private set; }
    private IReadOnlyList<Diagnostic> _action = [], _validation = [], _all = [];

    /// <summary>
    /// What the diagnostics panel shows: the result of the last action (open, save, generate, a refused edit) followed by what the
    /// background validation of the open mapping found. The two are kept apart so that validating after an edit does not wipe
    /// the message of the action.
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics
    {
        get => _all;
        private set
        {
            _action = value;
            _all = [.. _action, .. _validation];
        }
    }

    /// <summary>Replaces the background validation results. Nothing changes (and nobody is told) when they are the same as before.</summary>
    public void SetValidation(IReadOnlyList<Diagnostic> diagnostics)
    {
        if (_validation.SequenceEqual(diagnostics))
        {
            return;
        }
        _validation = diagnostics;
        _all = [.. _action, .. _validation];
        Raise();
    }
    public IReadOnlyList<string> TestOutput { get; private set; } = [];

    /// <summary>The mapping and rule a diagnostic pointed to, for the mapping workspace to show.</summary>
    public string? SelectedMappingId { get; private set; }
    public string? SelectedRuleId { get; private set; }

    /// <summary>A project file the user picked, relative to the project folder.</summary>
    public string? SelectedFile { get; private set; }

    /// <summary>Name of the running long operation, or null. While set, <see cref="Cancel"/> stops it.</summary>
    public string? Busy { get; private set; }

    public IReadOnlyList<string> RecentFolders => recent.Get();

    /// <summary>Goes up when the project's files change (open, new, upload), so cached schema models know to reload.</summary>
    public int FilesVersion { get; private set; }

    public event Action? Changed;

    // --- project -----------------------------------------------------------------------------------------------

    public async Task<bool> OpenAsync(string path, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            Diagnostics = [new Diagnostic(Severity.Error, ProjectDiagnosticCodes.ManifestMissing, "Type the path of a project folder or its *.zoatstudio.json file.")];
            Raise();
            return false;
        }
        var opened = await store.OpenAsync(path.Trim(), cancellationToken).ConfigureAwait(false);
        return Adopt(opened);
    }

    public async Task<bool> CreateAsync(string folder, string name, CancellationToken cancellationToken) =>
        Adopt(await store.CreateAsync(folder.Trim(), name, cancellationToken).ConfigureAwait(false));

    private bool Adopt(ProjectResult result)
    {
        Diagnostics = result.Diagnostics;
        if (result.Project is { } project && result.Succeeded)
        {
            Project = project;
            FilesVersion++;
            IsDirty = false;
            SelectedMappingId = SelectedRuleId = SelectedFile = null;
            _validation = [];
            TestOutput = [];
            Tests.Clear();
            recent.Add(project.Folder);
        }
        Raise();
        return result.Succeeded;
    }

    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (Project is null)
        {
            return;
        }
        // A mapping that fails the mapping JSON Schema would be written but could not be opened again. Refuse, write nothing.
        if (store.CheckBeforeSave(Project) is { Count: > 0 } violations)
        {
            Diagnostics =
            [
                new Diagnostic(Severity.Error, ProjectDiagnosticCodes.SaveRefused,
                    "Nothing was saved: a mapping is not valid against the mapping schema and could not be opened again. Fix the problems listed below, then save."),
                .. violations,
            ];
            Raise();
            return;
        }
        try
        {
            await store.SaveAsync(Project, cancellationToken).ConfigureAwait(false);
            Diagnostics = [];
            IsDirty = false;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Diagnostics = [new Diagnostic(Severity.Error, ProjectDiagnosticCodes.SaveFailed, $"The project could not be saved: {ex.Message}")];
        }
        Raise();
    }

    public async Task<string?> AddFileAsync(ProjectFileKind kind, string fileName, string content, bool overwrite, CancellationToken cancellationToken)
    {
        if (Project is null)
        {
            return null;
        }
        var (relative, problem) = await store.AddFileAsync(Project, kind, fileName, content, overwrite, cancellationToken).ConfigureAwait(false);
        Diagnostics = problem is null ? Diagnostics : [problem];
        if (relative is not null)
        {
            FilesVersion++;
        }
        Raise();
        return relative;
    }

    /// <summary>The root element name for the schema and samples picked for one side of a mapping, or null when it cannot be told.</summary>
    public Task<string?> SuggestRootAsync(string? schemaRef, IReadOnlyList<string> sampleRefs, CancellationToken cancellationToken) =>
        Project is not { } project
            ? Task.FromResult<string?>(null)
            : Task.Run(() => ProjectPipeline.SuggestRoot(project, schemaRef, sampleRefs), cancellationToken);

    /// <summary>Adds a mapping with its root container and selects it. The change is in memory until <see cref="SaveAsync"/>.</summary>
    public bool AddMapping(string id, string name, DocumentSpec source, DocumentSpec target)
    {
        if (Project is null)
        {
            return false;
        }
        var (project, problem) = ProjectEditor.AddMapping(Project, ProjectEditor.NewMapping(id, name, source, target));
        if (project is null)
        {
            Diagnostics = [problem!];
            Raise();
            return false;
        }
        Project = project;
        IsDirty = true;
        SelectedMappingId = id;
        SelectedRuleId = null;
        Diagnostics = [];
        Raise();
        return true;
    }

    // --- mapping edits -----------------------------------------------------------------------------------------

    /// <summary>The mapping the Mapping workspace shows: the selected one, else the first.</summary>
    public LoadedMapping? CurrentMapping =>
        Project is null ? null : Project.Mappings.FirstOrDefault(m => m.Definition.Id == SelectedMappingId) ?? Project.Mappings.FirstOrDefault();

    public void SelectMapping(string mappingId)
    {
        SelectedMappingId = mappingId;
        SelectedRuleId = null;
        Raise();
    }

    public void SelectRule(string? ruleId)
    {
        SelectedRuleId = ruleId;
        Raise();
    }

    /// <summary>Stores an edited definition, marks the project as having unsaved changes, and tells the components.</summary>
    public void ReplaceDefinition(string mappingId, MappingDefinition definition, string? selectRule = null)
    {
        if (Project is null)
        {
            return;
        }
        Project = ProjectEditor.WithDefinition(Project, mappingId, definition);
        IsDirty = true;
        SelectedMappingId = mappingId;
        if (selectRule is not null)
        {
            SelectedRuleId = selectRule;
        }
        Raise();
    }

    // --- long operations ---------------------------------------------------------------------------------------

    /// <summary>
    /// Ejects the current mapping: its XSLT, overrides included, becomes a hand-maintained file and the project is saved (the file and
    /// the manifest must agree). One way: the mapping is no longer regenerated.
    /// </summary>
    public Task EjectAsync(CancellationToken cancellationToken) => RunAsync("Ejecting to XSLT", async token =>
    {
        var mapping = CurrentMapping!;
        var result = await ProjectPipeline.EjectAsync(store, Project!, mapping, token).ConfigureAwait(false);
        if (result.Project is { } ejected)
        {
            Project = ejected;
            IsDirty = false;
        }
        return [.. result.Diagnostics];
    }, cancellationToken, clearOutput: false);

    public Task GenerateAsync(CancellationToken cancellationToken) => RunAsync("Generating", async token =>
    {
        var all = new List<Diagnostic>();
        foreach (var mapping in Project!.Mappings)
        {
            var generation = await Task.Run(() => ProjectPipeline.GenerateAndWriteAsync(store, Project, mapping, includeSuggested: false, token), token).ConfigureAwait(false);
            var ejected = ProjectPipeline.EjectedPath(Project, mapping.Definition.Id);
            all.AddRange(generation.Run.Diagnostics.Where(d => ejected is null || d.Severity == Severity.Error));
            TestOutput =
            [
                .. TestOutput,
                ejected is not null ? $"{mapping.Definition.Id}: ejected, kept {ejected} (not regenerated)"
                    : generation.WrittenPath is { } path ? $"{mapping.Definition.Id}: wrote {ProjectPaths.ToRelative(Project.Folder, path)}" : $"{mapping.Definition.Id}: nothing generated",
            ];
        }
        return all;
    }, cancellationToken, clearOutput: true);

    /// <summary>What the Test workspace shows: the structured result of every run, apart from the lines in the diagnostics panel.</summary>
    public TestRuns Tests { get; } = new();

    /// <summary>The command bar's Run tests: every case of every mapping, approved rules only, as the CLI does.</summary>
    public Task RunTestsAsync(CancellationToken cancellationToken) => RunTestCasesAsync(null, null, false, cancellationToken);

    /// <summary>
    /// Runs the test cases of one mapping (or of every mapping when <paramref name="mappingId"/> is null), all of them or only the
    /// named ones, with or without the suggested rules. Results go into <see cref="Tests"/>; the panel gets the PASS/FAIL lines and
    /// the diagnostics. A mapping that is ejected runs its hand-maintained file.
    /// </summary>
    public Task RunTestCasesAsync(string? mappingId, IReadOnlyCollection<string>? onlyCases, bool includeSuggested, CancellationToken cancellationToken) =>
        RunAsync("Running tests", async token =>
        {
            var all = new List<Diagnostic>();
            var registry = EngineRegistry.CreateDefault();
            var lines = new List<string>();
            var project = Project!;
            foreach (var mapping in project.Mappings.Where(m => mappingId is null || m.Definition.Id == mappingId))
            {
                var run = await Task.Run(() => ProjectPipeline.TestMappingAsync(project, mapping, includeSuggested, TimeSpan.FromSeconds(30), registry, onlyCases, token), token).ConfigureAwait(false);
                var ejected = ProjectPipeline.EjectedPath(project, mapping.Definition.Id) is not null;
                var cases = ProjectStore.FindTestCases(project, mapping.Definition.Id);
                Tests.Record(run, mapping.Definition, includeSuggested && !ejected, ejected, onlyCases,
                    name => cases.FirstOrDefault(c => c.Name == name)?.ExpectedPath is { } path && File.Exists(path) ? File.ReadAllText(path) : null);

                all.AddRange(run.Run.Diagnostics);
                if (run.EngineProblem is { } problem)
                {
                    all.Add(problem);
                }
                if (run.NoTestCases)
                {
                    lines.Add($"{run.MappingId}: no test cases found under tests/{run.MappingId}/");
                }
                if (run.Result is { } result)
                {
                    all.AddRange(result.CompileDiagnostics);
                    var preview = includeSuggested && !ejected ? " (preview: includes suggested rules)" : "";
                    foreach (var testCase in result.Cases)
                    {
                        lines.Add($"{(testCase.Passed ? "PASS" : "FAIL")} {run.MappingId}/{testCase.Name}{preview}");
                        all.AddRange(testCase.Diagnostics);
                    }
                }
            }
            TestOutput = lines;
            return all;
        }, cancellationToken, clearOutput: false);

    /// <summary>Runs a long operation with the Busy label, Cancel and the diagnostics it returns. Does nothing while another one runs.</summary>
    public Task RunOperationAsync(string name, Func<CancellationToken, Task<List<Diagnostic>>> work, CancellationToken cancellationToken) =>
        RunAsync(name, work, cancellationToken, clearOutput: false);

    private async Task RunAsync(string name, Func<CancellationToken, Task<List<Diagnostic>>> work, CancellationToken cancellationToken, bool clearOutput)
    {
        if (Project is null || Busy is not null)
        {
            return;
        }
        _operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Busy = name;
        if (clearOutput)
        {
            TestOutput = [];
        }
        Raise();
        try
        {
            Diagnostics = await work(_operation.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            Diagnostics = [new Diagnostic(Severity.Warning, ProjectDiagnosticCodes.OperationCancelled, $"{name} was cancelled.")];
        }
        finally
        {
            _operation.Dispose();
            _operation = null;
            Busy = null;
            Raise();
        }
    }

    /// <summary>Changes the label of the running operation, for example to show which part of a long run is under way. Ignored when idle.</summary>
    public void UpdateBusy(string label)
    {
        if (Busy is null || Busy == label)
        {
            return;
        }
        Busy = label;
        Raise();
    }

    public void Cancel() => _operation?.Cancel();

    /// <summary>Replaces the diagnostics shown in the panel, for example with the result of a background validation.</summary>
    public void Report(IReadOnlyList<Diagnostic> diagnostics)
    {
        Diagnostics = diagnostics;
        Raise();
    }

    // --- selection ---------------------------------------------------------------------------------------------

    /// <summary>A click on a diagnostic: a rule is selected for the mapping workspace, otherwise its file is.</summary>
    public void Select(Diagnostic diagnostic)
    {
        var location = diagnostic.Location;
        SelectedRuleId = location?.RuleId;
        SelectedFile = location?.File;
        SelectedMappingId = location?.RuleId is null ? SelectedMappingId : MappingIdOf(location.File) ?? SelectedMappingId;
        Raise();
    }

    public void SelectFile(string relativePath)
    {
        SelectedFile = relativePath;
        SelectedRuleId = null;
        SelectedMappingId = MappingIdOf(relativePath) ?? SelectedMappingId;
        Raise();
    }

    private string? MappingIdOf(string? file) =>
        file is null ? null : Project?.Mappings.FirstOrDefault(m => string.Equals(m.RelativePath, file, StringComparison.Ordinal))?.Definition.Id;

    private void Raise() => Changed?.Invoke();

    public void Dispose()
    {
        _operation?.Cancel();
        Changed = null;
    }
}
