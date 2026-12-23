using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Engines;
using ZoatStudio.Pipeline;

namespace ZoatStudio.Web.Services;

/// <summary>
/// One test case as last run. <see cref="Definition"/> is the mapping as it was then, so the page can tell when the mapping has
/// changed since (the result is stale). <see cref="IncludedSuggested"/> marks a preview run: its PASS is not a real PASS.
/// </summary>
public sealed record CaseRun(
    string MappingId, string CaseName, XsltTestCaseResult Result, string? ExpectedText, bool IncludedSuggested, bool Ejected, MappingDefinition Definition);

/// <summary>What a run found out about a whole mapping, apart from its cases: the compile problems, a missing engine, no test cases.</summary>
public sealed record MappingRunInfo(
    string MappingId, IReadOnlyList<Diagnostic> CompileDiagnostics, Diagnostic? EngineProblem, bool NoTestCases, bool IncludedSuggested, bool Ejected, MappingDefinition Definition);

/// <summary>
/// The structured results of test runs, kept per circuit. "Run all" and the command bar's Run tests replace a mapping's results;
/// "run one" replaces only that case, so the other results stay. The diagnostics panel's PASS/FAIL lines are made from the same runs.
/// </summary>
public sealed class TestRuns
{
    private readonly Dictionary<string, CaseRun> _cases = new(StringComparer.Ordinal);
    private readonly Dictionary<string, MappingRunInfo> _mappings = new(StringComparer.Ordinal);

    public CaseRun? Get(string mappingId, string caseName) => _cases.GetValueOrDefault(Key(mappingId, caseName));

    public MappingRunInfo? Info(string mappingId) => _mappings.GetValueOrDefault(mappingId);

    public void Clear()
    {
        _cases.Clear();
        _mappings.Clear();
    }

    /// <summary>Stores a run. <paramref name="onlyCases"/> is the filter the run used: null means every case of the mapping ran.</summary>
    public void Record(MappingTestRun run, MappingDefinition definition, bool includedSuggested, bool ejected, IReadOnlyCollection<string>? onlyCases,
        Func<string, string?> expectedTextOf)
    {
        var id = run.MappingId;
        _mappings[id] = new MappingRunInfo(id, run.Result?.CompileDiagnostics ?? [], run.EngineProblem, run.NoTestCases, includedSuggested, ejected, definition);
        if (onlyCases is null)
        {
            foreach (var key in _cases.Keys.Where(k => k.StartsWith(id + "/", StringComparison.Ordinal)).ToList())
            {
                _cases.Remove(key);
            }
        }
        foreach (var result in run.Result?.Cases ?? [])
        {
            _cases[Key(id, result.Name)] = new CaseRun(id, result.Name, result, expectedTextOf(result.Name), includedSuggested, ejected, definition);
        }
    }

    private static string Key(string mappingId, string caseName) => mappingId + "/" + caseName;
}
