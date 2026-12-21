using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Mapping;
using ZoatStudio.Pipeline;

namespace ZoatStudio.Web.Services;

/// <summary>
/// State of the Mapping workspace for one circuit: the schema models of the current mapping, which nodes are selected or being
/// dragged, and the editing operations. Edits go through <see cref="MappingEditor"/>; this class stores the result in
/// <see cref="WorkspaceState"/> and shows a refusal as a diagnostic. It holds no mapping logic.
/// </summary>
public sealed class MappingWorkspace : IDisposable
{
    private readonly WorkspaceState _state;
    private string? _loadedKey;
    private SchemaModel? _source, _target;

    public MappingWorkspace(WorkspaceState state)
    {
        _state = state;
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

    private void OnStateChanged() => Changed?.Invoke();

    public void Dispose()
    {
        _state.Changed -= OnStateChanged;
        Changed = null;
    }
}

/// <summary>The schema and samples picked for one side of a mapping.</summary>
public sealed record DocumentChoice(string? SchemaRef, IReadOnlyList<string> SampleRefs);
