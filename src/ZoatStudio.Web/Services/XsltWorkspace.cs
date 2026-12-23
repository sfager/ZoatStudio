using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Engines;
using ZoatStudio.Generator;
using ZoatStudio.Mapping;

namespace ZoatStudio.Web.Services;

/// <summary>A problem to show in the editor: lines are 1-based and inclusive.</summary>
public sealed record EditorMarker(int StartLine, int EndLine, string Message, Severity Severity);

/// <summary>One template of the generated stylesheet, for the list beside the editor.</summary>
public sealed record TemplateRow(string RuleId, string Target, int Depth, RuleStatus Status, bool HasOverride, bool InStylesheet);

/// <summary>
/// The XSLT workspace: the stylesheet generated from the mapping as it is now (saved or not), where each rule sits in it, what the
/// engine says about it, and the hand-written override of the selected rule. Generated in memory; nothing is written to disk
/// until Generate.
/// </summary>
public sealed class XsltWorkspace : IDisposable
{
    private readonly MappingWorkspace _mapping;
    private MappingDefinition? _from;
    private SchemaModel? _source, _target;
    private bool _fromSuggested;
    private string? _fromEjected;
    private string _ejectedText = "";
    private int _compileVersion;
    private string? _draftBase;

    public XsltWorkspace(MappingWorkspace mapping)
    {
        _mapping = mapping;
        _mapping.Changed += OnMappingChanged;
    }

    public event Action? Changed;

    public MappingWorkspace Mapping => _mapping;

    /// <summary>Also generate the suggested rules, to preview them. They are marked with warning ZS3005.</summary>
    public bool IncludeSuggested { get; private set; }

    public GenerationResult? Generation { get; private set; }

    public string Xslt => IsEjected ? _ejectedText : Generation?.Xslt ?? "";

    /// <summary>The project-relative path of this mapping's hand-maintained XSLT, or null when the mapping is still generated.</summary>
    public string? EjectedPath => _mapping.State.CurrentMapping is { } m ? _mapping.State.Project?.Manifest.EjectedPath(m.Definition.Id) : null;

    public bool IsEjected => EjectedPath is not null;

    /// <summary>Ejecting has been asked for and waits for a yes. Nothing is written until <see cref="EjectAsync"/>.</summary>
    public bool EjectRequested { get; private set; }

    /// <summary>True when the mapping generates without errors and no other operation runs, so it can be ejected.</summary>
    public bool CanEject => !IsEjected && Generation is { Xslt: not null, HasErrors: false } && _mapping.State.Busy is null;

    public void RequestEject()
    {
        EjectRequested = CanEject;
        Changed?.Invoke();
    }

    public void CancelEject()
    {
        EjectRequested = false;
        Changed?.Invoke();
    }

    /// <summary>Does the eject, once confirmed. See <see cref="WorkspaceState.EjectAsync"/>.</summary>
    public async Task EjectAsync(CancellationToken cancellationToken)
    {
        if (!EjectRequested || !CanEject)
        {
            return;
        }
        EjectRequested = false;
        await _mapping.State.EjectAsync(cancellationToken);
        Refresh();
        Changed?.Invoke();
    }

    /// <summary>What the engine said when it compiled the stylesheet, with the rule that owns each line. Empty until the compile finishes.</summary>
    public IReadOnlyList<Diagnostic> CompileDiagnostics { get; private set; } = [];

    /// <summary>How many compiles have finished. Tests wait on it.</summary>
    public int CompileRuns { get; private set; }

    public void SetIncludeSuggested(bool include)
    {
        if (IncludeSuggested == include)
        {
            return;
        }
        IncludeSuggested = include;
        Refresh();
        Changed?.Invoke();
    }

    // ---- generating -----------------------------------------------------------------------------------------------

    /// <summary>
    /// Generates again when the mapping, the documents or the preview setting changed since last time. Cheap otherwise.
    /// <paramref name="force"/> reads an ejected file again even when nothing in the mapping changed, because the file is edited elsewhere.
    /// </summary>
    public void Refresh(bool force = false)
    {
        if (_mapping.Definition is not { } definition)
        {
            Generation = null;
            _from = null;
            CompileDiagnostics = [];
            return;
        }
        var ejected = EjectedPath;
        if (ejected is not null)
        {
            // An ejected mapping is not generated: show the file as it is, and what the engine says about it.
            if (!force && ReferenceEquals(definition, _from) && ejected == _fromEjected)
            {
                return;
            }
            (_from, _fromEjected, Generation) = (definition, ejected, null);
            _ejectedText = ReadEjected(ejected);
            StartCompile(definition, _ejectedText, null);
            return;
        }
        if (_mapping.Source is not { } source || _mapping.Target is not { } target)
        {
            Generation = null;
            _from = null;
            CompileDiagnostics = [];
            return;
        }
        if (ReferenceEquals(definition, _from) && ReferenceEquals(source, _source) && ReferenceEquals(target, _target) && IncludeSuggested == _fromSuggested && _fromEjected is null)
        {
            return;
        }
        (_from, _source, _target, _fromSuggested, _fromEjected) = (definition, source, target, IncludeSuggested, null);
        Generation = Generate(definition, source, target);
        SyncDraft();
        StartCompile(definition, Generation.Xslt, Generation);
    }

    private GenerationResult Generate(MappingDefinition definition, SchemaModel source, SchemaModel target) =>
        new XsltGenerator(new MappingValidator()).Generate(definition, source, target,
            new GenerationOptions(IncludeSuggested, _mapping.State.CurrentMapping is { } m ? Path.GetFileName(m.RelativePath) : null));

    private string ReadEjected(string relative)
    {
        var project = _mapping.State.Project;
        return project is not null && ZoatStudio.Projects.ProjectPaths.TryResolve(project.Folder, relative, out var full) && File.Exists(full) ? File.ReadAllText(full) : "";
    }

    private void StartCompile(MappingDefinition definition, string? xslt, GenerationResult? generation)
    {
        var version = ++_compileVersion;
        if (string.IsNullOrEmpty(xslt))
        {
            CompileDiagnostics = [];
            return;
        }
        var preferred = _mapping.State.Project?.Manifest.Engines.GetValueOrDefault(definition.Output.XsltVersion == XsltVersion.V1_0 ? "1.0" : "2.0");
        _ = Task.Run(async () =>
        {
            var (engine, problem) = EngineRegistry.CreateDefault().Resolve(definition.Output.XsltVersion, preferred);
            IReadOnlyList<Diagnostic> found;
            if (engine is null)
            {
                found = problem is null ? [] : [problem];
            }
            else
            {
                var result = await engine.CompileAsync(xslt, CancellationToken.None).ConfigureAwait(false);
                found = [.. result.Diagnostics.Select(d => d.Location?.Line is { } line && generation?.RuleAtLine(line) is { } owner ? d with { Location = d.Location with { RuleId = owner } } : d)];
            }
            if (version != _compileVersion)
            {
                return;   // the mapping changed while the engine worked; a newer compile will report
            }
            CompileDiagnostics = found;
            CompileRuns++;
            Changed?.Invoke();
        });
    }

    // ---- what the page shows --------------------------------------------------------------------------------------

    /// <summary>Generation and compile problems as editor markers. A diagnostic with a line goes there; one with only a rule goes on the rule's lines.</summary>
    public IReadOnlyList<EditorMarker> Markers
    {
        get
        {
            if (Generation is null && !IsEjected)
            {
                return [];
            }
            var markers = new List<EditorMarker>();
            foreach (var diagnostic in (Generation?.Diagnostics ?? []).Concat(CompileDiagnostics))
            {
                if (diagnostic.Location?.Line is { } line)
                {
                    markers.Add(new EditorMarker(line, line, $"{diagnostic.Code}: {diagnostic.Message}", diagnostic.Severity));
                }
                else if (diagnostic.Location?.RuleId is { } id && Generation is not null && Generation.RuleLines.TryGetValue(id, out var range))
                {
                    markers.Add(new EditorMarker(range.Start, range.End, $"{diagnostic.Code}: {diagnostic.Message}", diagnostic.Severity));
                }
            }
            return markers;
        }
    }

    /// <summary>The lines of every overridden template, so the editor can mark them.</summary>
    public IReadOnlyList<LineRange> OverriddenRanges =>
        Generation is null || _mapping.Definition is not { } d
            ? []
            : [.. d.Overrides.Where(o => Generation.RuleLines.ContainsKey(o.RuleId)).Select(o => Generation.RuleLines[o.RuleId])];

    /// <summary>The lines of the selected rule in the stylesheet, or null when it has none (not generated, or nothing selected).</summary>
    public LineRange? SelectedRange =>
        Generation is not null && _mapping.State.SelectedRuleId is { } id && Generation.RuleLines.TryGetValue(id, out var range) ? range : null;

    /// <summary>The container and repeat rules, which are the ones with a template. Each shows whether it is overridden.</summary>
    public IReadOnlyList<TemplateRow> Templates
    {
        get
        {
            if (_mapping.Definition is not { } definition)
            {
                return [];
            }
            var rows = new List<TemplateRow>();
            void Walk(IEnumerable<MappingRule> rules, int depth, string parent)
            {
                foreach (var rule in rules)
                {
                    var path = parent + "/" + rule.Target;
                    if (rule.Node is RuleNode.Container or RuleNode.Repeat)
                    {
                        rows.Add(new TemplateRow(rule.Id, path, depth, rule.Status, HasOverride(rule.Id), Generation?.RuleLines.ContainsKey(rule.Id) == true));
                        Walk(rule.Children ?? [], depth + 1, path);
                    }
                }
            }
            Walk(definition.Rules, 0, "");
            return rows;
        }
    }

    /// <summary>Selects the rule that owns a line of the stylesheet. The editor calls this when the cursor moves.</summary>
    public void SelectLine(int line)
    {
        if (Generation?.RuleAtLine(line) is { } id && id != _mapping.State.SelectedRuleId)
        {
            _mapping.State.SelectRule(id);
        }
    }

    // ---- overrides ------------------------------------------------------------------------------------------------

    public bool HasOverride(string ruleId) => _mapping.Definition?.Overrides.Any(o => o.RuleId == ruleId) == true;

    /// <summary>True when the rule has a template that can be overridden (a container or repeat rule).</summary>
    public bool CanOverride(string ruleId) =>
        _mapping.Definition is { } d && RuleIds.All(d.Rules).FirstOrDefault(r => r.Id == ruleId) is { Node: RuleNode.Container or RuleNode.Repeat };

    /// <summary>
    /// Copies the generated template of a rule into an override, ready to edit. The text is cut from a stylesheet made without
    /// this rule's override, so it is what the generator would write. Returns false and reports why when it cannot (for example
    /// a rule that is only suggested while suggested rules are not included).
    /// </summary>
    public bool CreateOverride(string ruleId)
    {
        if (_mapping.Definition is not { } definition || _mapping.Source is not { } source || _mapping.Target is not { } target)
        {
            return false;
        }
        var without = definition with { Overrides = [.. definition.Overrides.Where(o => o.RuleId != ruleId)] };
        var generation = Generate(without, source, target);
        if (generation.Xslt is null)
        {
            _mapping.State.Report([.. generation.Diagnostics]);
            return false;
        }
        var (xslt, problem) = RuleOverrides.GeneratedTemplate(generation.Xslt, without, ruleId);
        if (xslt is null)
        {
            _mapping.State.Report([new Diagnostic(Severity.Error, MappingDiagnosticCodes.OverrideRule, $"Cannot override '{ruleId}': {problem}.", new DiagnosticLocation(RuleId: ruleId))]);
            return false;
        }
        return _mapping.SetOverride(ruleId, xslt);
    }

    public bool RemoveOverride(string ruleId) => _mapping.RemoveOverride(ruleId);

    /// <summary>The rule whose override is being edited: the selected rule.</summary>
    public string? DraftRuleId { get; private set; }

    /// <summary>The text in the override editor. It follows the selection, never the generated stylesheet, so typing is not overwritten.</summary>
    public string Draft { get; private set; } = "";

    public void SetDraft(string text)
    {
        if (text != Draft)
        {
            Draft = text;
            Changed?.Invoke();
        }
    }

    /// <summary>True when the draft differs from the override stored in the mapping.</summary>
    public bool DraftChanged => DraftRuleId is not null && Draft != (_draftBase ?? "");

    /// <summary>Why the draft cannot be applied, or null when it can.</summary>
    public string? DraftProblem =>
        DraftRuleId is { } id && _mapping.Definition is { } d ? RuleOverrides.Set(d, id, Draft, DateTimeOffset.UnixEpoch).Problem?.Message : null;

    public bool ApplyDraft() => DraftRuleId is { } id && DraftProblem is null && _mapping.SetOverride(id, Draft);

    public void DiscardDraft()
    {
        Draft = _draftBase ?? "";
        Changed?.Invoke();
    }

    /// <summary>
    /// Loads the draft when the selection moves to another rule, or when the stored override changed some other way (apply, remove,
    /// an edit on the Mapping page). While someone types, neither changes, so the draft is left alone.
    /// </summary>
    private void SyncDraft()
    {
        var id = _mapping.State.SelectedRuleId;
        var stored = id is null ? null : _mapping.Definition?.Overrides.FirstOrDefault(o => o.RuleId == id)?.Xslt;
        if (id != DraftRuleId || stored != _draftBase)
        {
            DraftRuleId = id;
            _draftBase = stored;
            Draft = stored ?? "";
        }
    }

    private void OnMappingChanged()
    {
        Refresh();
        SyncDraft();
        Changed?.Invoke();
    }

    public void Dispose() => _mapping.Changed -= OnMappingChanged;
}
