using ZoatStudio.AI;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Mapping;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Web.Services;

/// <summary>
/// State of the Mapping workspace for one circuit: the schema models of the current mapping, which nodes are selected or being
/// dragged, and the editing operations. Edits go through <see cref="MappingEditor"/>; this class stores the result in
/// <see cref="WorkspaceState"/> and shows a refusal as a diagnostic. It holds no mapping logic.
/// </summary>
public sealed class MappingWorkspace : IDisposable
{
    private readonly WorkspaceState _state;
    private readonly IAiClientSource _clients;
    private readonly AiSettingsLocation _aiSettings;
    private readonly IJsonSchemaValidator _schemaValidator;
    private string? _loadedKey;
    private SchemaModel? _source, _target;

    public MappingWorkspace(WorkspaceState state, IAiClientSource clients, AiSettingsLocation aiSettings, IJsonSchemaValidator schemaValidator)
    {
        _state = state;
        _clients = clients;
        _aiSettings = aiSettings;
        _schemaValidator = schemaValidator;
        _state.Changed += OnStateChanged;
    }

    public event Action? Changed;

    public SchemaModel? Source => _source;
    public SchemaModel? Target => _target;
    public bool IsLoading { get; private set; }

    /// <summary>The source node picked in the source tree, for the "Map" button.</summary>
    public SchemaNode? SelectedSource { get; private set; }

    /// <summary>The target node picked in the rule tree, for the "Map" button.</summary>
    public SchemaNode? SelectedTarget { get; private set; }

    /// <summary>The source node being dragged. Held here because a drag between two components cannot rely on the browser's data transfer.</summary>
    public SchemaNode? Dragging { get; private set; }

    public MappingDefinition? Definition => _state.CurrentMapping?.Definition;

    public MappingRule? SelectedRule =>
        Definition is { } definition && _state.SelectedRuleId is { } id ? RuleIds.All(definition.Rules).FirstOrDefault(r => r.Id == id) : null;

    public IReadOnlyList<RuleTreeNode> RuleTree =>
        Definition is { } definition && _target is not null ? RuleTreeBuilder.Build(definition, _target) : [];

    public WorkspaceState State => _state;

    // ---- filters and rule diagnostics ----------------------------------------------------------------------------

    public RuleFilter Filter { get; private set; } = RuleFilter.All;

    public void SetFilter(RuleFilter filter)
    {
        Filter = filter;
        Changed?.Invoke();
    }

    /// <summary>The rule tree after the filter. Unfiltered it is the whole tree.</summary>
    public IReadOnlyList<RuleTreeNode> VisibleRuleTree => RuleTreeFilter.Apply(RuleTree, Filter, RuleIdsWithDiagnostics);

    /// <summary>How many nodes each filter would show, for the filter buttons.</summary>
    public int CountFor(RuleFilter filter) => RuleTreeFilter.Count(RuleTree, filter, RuleIdsWithDiagnostics);

    private MappingDefinition? _validatedDefinition;
    private SchemaModel? _validatedSource, _validatedTarget;
    private IReadOnlyList<Diagnostic> _validation = [];

    /// <summary>What the mapping validator says about the current definition. Cached until the definition or a model changes.</summary>
    public IReadOnlyList<Diagnostic> Validation
    {
        get
        {
            if (Definition is not { } definition || _source is null || _target is null)
            {
                return [];
            }
            if (!ReferenceEquals(definition, _validatedDefinition) || !ReferenceEquals(_source, _validatedSource) || !ReferenceEquals(_target, _validatedTarget))
            {
                _validation = new MappingValidator().Validate(definition, _source, _target);
                (_validatedDefinition, _validatedSource, _validatedTarget) = (definition, _source, _target);
            }
            return _validation;
        }
    }

    public IReadOnlySet<string> RuleIdsWithDiagnostics =>
        Validation.Select(d => d.Location?.RuleId).OfType<string>().ToHashSet(StringComparer.Ordinal);

    /// <summary>The target schema node a rule writes to, or null when the rule's target is not in the schema.</summary>
    public SchemaNode? SchemaNodeOf(string ruleId)
    {
        SchemaNode? Search(IEnumerable<RuleTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                if (node.Rules.Any(r => r.Id == ruleId))
                {
                    return node.Schema;
                }
                if (Search(node.Children) is { } inner)
                {
                    return inner;
                }
            }
            return null;
        }
        return Search(RuleTree);
    }

    // ---- models ------------------------------------------------------------------------------------------------

    /// <summary>Analyses the source and target of the current mapping. Cached until the mapping changes or a file is added.</summary>
    public async Task EnsureModelsAsync(CancellationToken cancellationToken)
    {
        if (_state.Project is not { } project || _state.CurrentMapping is not { } mapping)
        {
            _source = _target = null;
            _loadedKey = null;
            return;
        }
        var definitionKey = mapping.Definition;
        var key = $"{project.Folder}|{definitionKey.Id}|{_state.FilesVersion}|{definitionKey.Source.SchemaRef}|{string.Join(',', definitionKey.Source.SampleRefs)}|{definitionKey.Target.SchemaRef}|{string.Join(',', definitionKey.Target.SampleRefs)}";
        if (key == _loadedKey || IsLoading)
        {
            return;
        }
        IsLoading = true;
        Changed?.Invoke();
        try
        {
            var diagnostics = new List<Diagnostic>();
            var definition = mapping.Definition;
            // Analyse off the dispatcher, but resume on it (no ConfigureAwait(false)): the state below is read by renders, and a
            // half-updated state (models set, drag not yet cleared) let a drop that began in between be lost.
            var (source, target) = await Task.Run(() => (
                ProjectPipeline.AnalyzeDocument(project, definition.Source, "source", diagnostics),
                ProjectPipeline.AnalyzeDocument(project, definition.Target, "target", diagnostics)), cancellationToken);
            SelectedSource = SelectedTarget = Dragging = null;
            (_source, _target) = (source, target);
            _loadedKey = key;
            if (diagnostics.Count > 0)
            {
                _state.Report(diagnostics);
            }
        }
        finally
        {
            IsLoading = false;
            ScheduleValidation();
            Changed?.Invoke();
        }
    }

    // ---- selection and drag ------------------------------------------------------------------------------------

    public void SelectSource(SchemaNode? node)
    {
        SelectedSource = node;
        Changed?.Invoke();
    }

    public void SelectTarget(SchemaNode? node)
    {
        SelectedTarget = node;
        Changed?.Invoke();
    }

    public void BeginDrag(SchemaNode node)
    {
        Dragging = node;
        SelectedSource = node;
        Changed?.Invoke();
    }

    public void EndDrag()
    {
        Dragging = null;
        Changed?.Invoke();
    }

    // ---- edits -------------------------------------------------------------------------------------------------

    /// <summary>The drop: the node being dragged onto a target node.</summary>
    public bool DropOn(SchemaNode targetNode)
    {
        var dragged = Dragging;
        Dragging = null;
        return dragged is not null && Map(dragged, targetNode);
    }

    /// <summary>The click path: the selected source node onto the selected target node.</summary>
    public bool MapSelected() => SelectedSource is { } s && SelectedTarget is { } t && Map(s, t);

    public bool Map(SchemaNode sourceNode, SchemaNode targetNode) =>
        Apply(editor => editor.MapNode(Definition!, sourceNode, targetNode));

    public bool AddRuleFor(SchemaNode targetNode) => Apply(editor => editor.AddRule(Definition!, targetNode));

    public bool Update(string ruleId, Func<MappingRule, MappingRule> change) => Apply(editor => editor.UpdateRule(Definition!, ruleId, change), keepSelection: true);

    public bool SetNodeType(string ruleId, RuleNode node) => Apply(editor => editor.SetNodeType(Definition!, ruleId, node), keepSelection: true);

    public bool SetValue(string ruleId, ValueExpr? value) => Apply(editor => editor.SetValue(Definition!, ruleId, value), keepSelection: true);

    /// <summary>Approves, rejects, or puts back to "suggested" (undoing a review).</summary>
    public bool SetStatus(string ruleId, RuleStatus status)
    {
        var result = RuleReview.SetStatus(Definition!, ruleId, status);
        return Commit(result);
    }

    /// <summary>Adds or replaces the hand-written XSLT of a container or repeat rule. The selection stays where it is.</summary>
    public bool SetOverride(string ruleId, string xslt) =>
        Definition is { } definition && Commit(RuleOverrides.Set(definition, ruleId, xslt, Clock()));

    /// <summary>Removes the override of a rule, which returns it to generated output.</summary>
    public bool RemoveOverride(string ruleId) =>
        Definition is { } definition && Commit(RuleOverrides.Remove(definition, ruleId));

    /// <summary>The time stamped on an override. Tests replace it.</summary>
    public Func<DateTimeOffset> Clock { get; set; } = () => DateTimeOffset.UtcNow;

    /// <summary>The rules "Approve all" would approve right now.</summary>
    public int ApprovableAtLeast(double threshold) => Definition is { } d ? RuleReview.ApprovableAtLeast(d, threshold).Count : 0;

    /// <summary>Approves the suggested rules with a confidence of at least the threshold. Returns how many.</summary>
    public int ApproveAtLeast(double threshold)
    {
        if (Definition is not { } definition || _state.CurrentMapping is not { } mapping)
        {
            return 0;
        }
        var (updated, count) = RuleReview.ApproveAtLeast(definition, threshold);
        if (count > 0)
        {
            _state.ReplaceDefinition(mapping.Definition.Id, updated);
        }
        return count;
    }

    public bool Remove(string ruleId)
    {
        var removed = Apply(editor => editor.RemoveRule(Definition!, ruleId), keepSelection: true);
        if (removed && _state.SelectedRuleId == ruleId)
        {
            _state.SelectRule(null);
        }
        return removed;
    }

    /// <summary>
    /// Changes the schema and samples of one side. A blank root element is filled in from the new files; an existing root is kept,
    /// because the rules refer to it.
    /// </summary>
    public async Task SetDocumentsAsync(bool source, DocumentChoice choice, CancellationToken cancellationToken)
    {
        if (_state.CurrentMapping is not { } mapping)
        {
            return;
        }
        var spec = source ? mapping.Definition.Source : mapping.Definition.Target;
        var root = string.IsNullOrWhiteSpace(spec.Root) ? await _state.SuggestRootAsync(choice.SchemaRef, choice.SampleRefs, cancellationToken) ?? "" : spec.Root;
        var updated = spec with { Root = root, SchemaRef = string.IsNullOrWhiteSpace(choice.SchemaRef) ? null : choice.SchemaRef, SampleRefs = choice.SampleRefs };
        _state.ReplaceDefinition(mapping.Definition.Id, source ? mapping.Definition with { Source = updated } : mapping.Definition with { Target = updated });
    }

    /// <summary>Replaces parameters or lookup tables, which the value forms pick from.</summary>
    public void ReplaceDeclarations(IReadOnlyList<StylesheetParameter> parameters, IReadOnlyList<LookupTable> tables)
    {
        if (_state.CurrentMapping is { } mapping)
        {
            _state.ReplaceDefinition(mapping.Definition.Id, mapping.Definition with { Parameters = parameters, LookupTables = tables });
        }
    }

    private bool Commit(EditResult result)
    {
        if (!result.Succeeded || _state.CurrentMapping is not { } mapping)
        {
            if (result.Problem is not null) { _state.Report([result.Problem]); }
            return false;
        }
        _state.ReplaceDefinition(mapping.Definition.Id, result.Definition);
        return true;
    }

    private bool Apply(Func<MappingEditor, EditResult> edit, bool keepSelection = false)
    {
        if (Definition is null || _source is null || _target is null || _state.CurrentMapping is not { } mapping)
        {
            return false;
        }
        var result = edit(new MappingEditor(_source, _target));
        if (!result.Succeeded)
        {
            _state.Report([result.Problem!]);
            return false;
        }
        _state.ReplaceDefinition(mapping.Definition.Id, result.Definition, keepSelection ? null : result.RuleId);
        return true;
    }

    private void OnStateChanged()
    {
        ScheduleValidation();
        Changed?.Invoke();
    }

    // ---- Analyze with AI ----------------------------------------------------------------------------------------

    /// <summary>What the person typed to guide the model: one hint per line.</summary>
    public string AiHint { get; set; } = "";

    /// <summary>Whether sample values may be sent to the model. Null follows the project's setting.</summary>
    public bool? AiShareSampleValues { get; set; }

    public bool ShareSampleValues => AiShareSampleValues ?? _state.Project?.Manifest.Ai.ShareSampleValues ?? true;

    /// <summary>Questions the model asked in the last run. Answer them in the hint box and run again.</summary>
    public IReadOnlyList<string> AiQuestions { get; private set; } = [];

    /// <summary>One line about the last run, for the AI panel.</summary>
    public string? AiSummary { get; private set; }

    public bool CanAnalyze => _state.Project is not null && _state.Busy is null && !IsLoading && _source is not null && _target is not null && Definition is not null;

    /// <summary>The profile the project asks for, or null (with the reason in <paramref name="problem"/>) when it is not defined.</summary>
    public AiProviderProfile? Profile(out AiAppSettings settings, out string? problem)
    {
        var (loaded, settingsProblem) = _aiSettings.Load();
        settings = loaded;
        var name = _state.Project?.Manifest.Ai.Profile;
        var profile = loaded.Resolve(name);
        problem = profile is null ? $"The AI profile '{name}' is not defined in settings.json." : settingsProblem;
        return profile;
    }

    /// <summary>
    /// Asks the model for rule suggestions for the current mapping and stores the merged result (unsaved, like any edit).
    /// Approved, user and rejected rules are kept by the merger; earlier suggestions are replaced. Shows progress and Cancel through
    /// the busy state. If the mapping is edited while the model works, the result is discarded (ZS2060) rather than overwrite the edit.
    /// </summary>
    public Task AnalyzeWithAiAsync(CancellationToken cancellationToken)
    {
        if (!CanAnalyze)
        {
            return Task.CompletedTask;
        }
        var project = _state.Project!;
        var mapping = _state.CurrentMapping!;
        var started = mapping.Definition;
        var (source, target) = (_source!, _target!);
        var hints = AiHint.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var share = ShareSampleValues;
        return _state.RunOperationAsync("Analyzing with AI", async token =>
        {
            AiSummary = null;
            AiQuestions = [];
            var profile = Profile(out var settings, out var problem);
            if (profile is null)
            {
                return [new Diagnostic(Severity.Error, AiDiagnosticCodes.UnknownProfile, problem!)];
            }
            using var client = _clients.Create(profile, out var clientProblem);
            if (client is null)
            {
                return [new Diagnostic(Severity.Error, AiDiagnosticCodes.ClientUnavailable, clientProblem ?? "The AI client could not be created.")];
            }
            var log = new FolderAiRunLog(Path.Combine(project.Folder, ".zoatstudio", "ai-log"));
            var analyzer = new MappingAnalyzer(client, _schemaValidator, new MappingValidator(), log, profile.UsesSchema);
            var analysis = await analyzer.AnalyzeAsync(source, target, new MappingAnalysisOptions(started, hints, share, new CallbackProgress<AnalysisProgress>(p =>
                {
                    if (p.Parts > 1)
                    {
                        _state.UpdateBusy($"Analyzing with AI (part {p.Part} of {p.Parts})");
                    }
                })), token);
            var diagnostics = analysis.Diagnostics.ToList();
            AiQuestions = analysis.Questions;
            if (analysis.Definition is null)
            {
                AiSummary = "The model gave nothing usable. No rules were changed.";
                return diagnostics;
            }
            if (!ReferenceEquals(started, Definition))
            {
                diagnostics.Add(new Diagnostic(Severity.Warning, ProjectDiagnosticCodes.EditedDuringAnalysis,
                    "The mapping was edited while the AI was working, so its suggestions were discarded. Run Analyze with AI again."));
                AiSummary = "Suggestions discarded because the mapping changed.";
                return diagnostics;
            }
            var suggested = RuleIds.All(analysis.Definition.Rules).Where(r => r.Status == RuleStatus.Suggested && r.Origin == RuleOrigin.Ai).ToList();
            var low = suggested.Count(r => r.Confidence is { } c && c < settings.ConfidenceThreshold);
            // The summary is set before the result is stored, so the change notification that follows renders both together.
            AiSummary = $"{suggested.Count} suggested rule(s) from {profile.Provider} ({profile.Model}); {low} below confidence {settings.ConfidenceThreshold:0.##}. Review them in the rule tree.";
            _state.ReplaceDefinition(started.Id, analysis.Definition);
            return diagnostics;
        }, cancellationToken);
    }

    // ---- background validation ---------------------------------------------------------------------------------

    /// <summary>How long edits must stop before the mapping is validated again (the guide says 300 ms).</summary>
    public TimeSpan ValidationDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    /// <summary>How many times the validator has run in the background; for tests.</summary>
    public int ValidationRuns { get; private set; }

    private CancellationTokenSource? _validationTimer;
    private MappingDefinition? _scheduledDefinition;
    private SchemaModel? _scheduledSource, _scheduledTarget;

    /// <summary>
    /// Validates after the definition (or a model) changed, once edits have paused. Each new change restarts the wait, so a burst of
    /// edits gives one run. The validator works on immutable values, so it runs off the dispatcher; the result is published only if
    /// it is still for the current definition.
    /// </summary>
    private void ScheduleValidation()
    {
        var definition = Definition;
        if (ReferenceEquals(definition, _scheduledDefinition) && ReferenceEquals(_source, _scheduledSource) && ReferenceEquals(_target, _scheduledTarget))
        {
            return;
        }
        (_scheduledDefinition, _scheduledSource, _scheduledTarget) = (definition, _source, _target);
        _validationTimer?.Cancel();
        if (definition is null || _source is null || _target is null)
        {
            _validationTimer = null;
            _state.SetValidation([]);
            return;
        }
        var timer = _validationTimer = new CancellationTokenSource();
        var (source, target) = (_source, _target);
        _ = ValidateAfterPauseAsync(definition, source, target, timer.Token);
    }

    private async Task ValidateAfterPauseAsync(MappingDefinition definition, SchemaModel source, SchemaModel target, CancellationToken token)
    {
        try
        {
            await Task.Delay(ValidationDelay, token);
            var found = await Task.Run(() => new MappingValidator().Validate(definition, source, target), token);
            if (token.IsCancellationRequested || !ReferenceEquals(definition, Definition))
            {
                return;
            }
            ValidationRuns++;
            (_validatedDefinition, _validatedSource, _validatedTarget, _validation) = (definition, source, target, found);
            _state.SetValidation(found);
        }
        catch (OperationCanceledException)
        {
            // A newer edit restarted the wait.
        }
    }

    public void Dispose()
    {
        _state.Changed -= OnStateChanged;
        _validationTimer?.Cancel();
        Changed = null;
    }
}

/// <summary>The schema and samples picked for one side of a mapping.</summary>
public sealed record DocumentChoice(string? SchemaRef, IReadOnlyList<string> SampleRefs);
