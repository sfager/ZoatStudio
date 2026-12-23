using System.Xml.Linq;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Projects;
using ZoatStudio.Engines;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Web.Services;

/// <summary>How a test case stands on the page.</summary>
public enum CaseStatus
{
    NotRun,
    Passed,
    Failed,
}

/// <summary>A row of the case list.</summary>
public sealed record CaseRow(string Name, CaseStatus Status, bool Stale, bool Preview, bool HasExpected, TimeSpan? Duration);

/// <summary>
/// The Test workspace's view of a mapping's test cases and their last results. It runs through the same pipeline as the CLI and the
/// command bar (<see cref="WorkspaceState.RunTestCasesAsync"/>); this class only chooses what to run and shapes what the page shows.
/// </summary>
public sealed class TestWorkspace : IDisposable
{
    private readonly MappingWorkspace _mapping;

    public TestWorkspace(MappingWorkspace mapping)
    {
        _mapping = mapping;
        _mapping.State.Changed += OnChanged;
    }

    public event Action? Changed;

    public MappingWorkspace Mapping => _mapping;

    /// <summary>Preview the suggested rules in the next run. A passing preview is shown as a preview and never counts as a real pass.</summary>
    public bool IncludeSuggested { get; private set; }

    public string? SelectedCase { get; private set; }

    public void SetIncludeSuggested(bool value)
    {
        IncludeSuggested = value;
        Changed?.Invoke();
    }

    public void SelectCase(string? name)
    {
        SelectedCase = name;
        Changed?.Invoke();
    }

    public string? MappingId => _mapping.State.CurrentMapping?.Definition.Id;

    public bool IsEjected => MappingId is { } id && _mapping.State.Project is { } p && ProjectPipeline.EjectedPath(p, id) is not null;

    public MappingRunInfo? Info => MappingId is { } id ? _mapping.State.Tests.Info(id) : null;

    public IReadOnlyList<CaseRow> Cases
    {
        get
        {
            if (_mapping.State.Project is not { } project || MappingId is not { } id)
            {
                return [];
            }
            return [.. ProjectStore.FindTestCases(project, id).Select(c =>
            {
                var run = _mapping.State.Tests.Get(id, c.Name);
                return new CaseRow(c.Name,
                    run is null ? CaseStatus.NotRun : run.Result.Passed ? CaseStatus.Passed : CaseStatus.Failed,
                    run is not null && IsStale(run.Definition),
                    run?.IncludedSuggested == true,
                    c.ExpectedPath is not null,
                    run?.Result.Duration);
            })];
        }
    }

    public CaseRun? Selected => MappingId is { } id && SelectedCase is { } name ? _mapping.State.Tests.Get(id, name) : null;

    /// <summary>The mapping has been edited since this was run, so it says nothing about the mapping as it is now.</summary>
    public bool IsStale(ZoatStudio.Core.Mapping.MappingDefinition ranWith) => !ReferenceEquals(ranWith, _mapping.State.CurrentMapping?.Definition);

    public Task RunAllAsync(CancellationToken cancellationToken) =>
        MappingId is { } id ? _mapping.State.RunTestCasesAsync(id, null, IncludeSuggested, cancellationToken) : Task.CompletedTask;

    public Task RunCaseAsync(string name, CancellationToken cancellationToken) =>
        MappingId is { } id ? _mapping.State.RunTestCasesAsync(id, [name], IncludeSuggested, cancellationToken) : Task.CompletedTask;

    /// <summary>
    /// The two sides of the diff, read the same way and written the same way, so indentation, the XML declaration and attribute layout
    /// do not show as differences the runner did not count. A side that is not well-formed XML is shown as it is.
    /// </summary>
    public static (string Expected, string Actual) DiffTexts(string expected, string actual) => (Normalize(expected), Normalize(actual));

    private static string Normalize(string xml)
    {
        try
        {
            var document = XmlDiff.Parse(xml);
            // Indentation between elements is layout: drop it, so the same document indented differently reads the same.
            document.Descendants().Nodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value) && t.Parent!.HasElements).ToList().ForEach(t => t.Remove());
            return (document.Root ?? throw new System.Xml.XmlException("The document has no root element.")).ToString();
        }
        catch (System.Xml.XmlException)
        {
            return xml;
        }
    }

    /// <summary>
    /// Diagnostics whose line is a line of the output (the schema check, ZS4005) become markers on the output. Lines of other
    /// diagnostics belong to the stylesheet or the input, so they are not put on the output.
    /// </summary>
    public static IReadOnlyList<EditorMarker> OutputMarkers(CaseRun run) =>
        [.. run.Result.Diagnostics
            .Where(d => d.Code == EngineDiagnosticCodes.OutputSchemaViolation && d.Location?.Line is > 0)
            .Select(d => new EditorMarker(d.Location!.Line!.Value, d.Location.Line!.Value, d.Message, d.Severity))];

    private void OnChanged() => Changed?.Invoke();

    public void Dispose() => _mapping.State.Changed -= OnChanged;
}
