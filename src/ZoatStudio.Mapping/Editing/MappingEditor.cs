using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Mapping;

/// <summary>
/// Every change a user can make to a mapping in the workspace, as plain functions from one definition to the next. The UI calls
/// these and shows the result; it holds no mapping logic. Edits never throw for user mistakes: a refused edit returns the
/// unchanged definition and a diagnostic.
/// </summary>
/// <remarks>Rules for drops are in docs/decisions/0011-mapping-editor-and-save-gate.md.</remarks>
public sealed class MappingEditor(SchemaModel source, SchemaModel target)
{
    // ---- map (drop) ---------------------------------------------------------------------------------------------

    /// <summary>
    /// Maps a source node onto a target node: creates the rule (and any missing container rules above it), or updates the rule
    /// that is already there. Paths are written relative to the source context the rule runs in.
    /// </summary>
    public EditResult MapNode(MappingDefinition definition, SchemaNode sourceNode, SchemaNode targetNode)
    {
        try
        {
            var sourceStack = StackOf(source, sourceNode) ?? throw Refuse(MappingDiagnosticCodes.UnknownEditTarget, $"'{sourceNode.Path}' is not in the source schema.");
            var targetStack = StackOf(target, targetNode) ?? throw Refuse(MappingDiagnosticCodes.UnknownEditTarget, $"'{targetNode.Path}' is not in the target schema.");
            var plan = Classify(sourceNode, targetNode);
            return Place(definition, targetStack, sourceStack, (existing, name, id, scope) =>
            {
                var rule = existing ?? new MappingRule(id, name, plan.Node);
                rule = rule with { Target = name, Node = plan.Node, Status = RuleStatus.Approved, Origin = RuleOrigin.User, Confidence = null, Rationale = null };
                switch (plan.Node)
                {
                    case RuleNode.Container:
                        rule = rule with { Context = scope.PathFromParent() };
                        break;
                    case RuleNode.Repeat:
                        rule = rule with
                        {
                            ForEach = scope.PathFromParent(),
                            Value = plan.SimpleItems ? new PathExpr(".") : null,
                            Children = plan.SimpleItems ? null : existing?.Children ?? [],
                        };
                        break;
                    default:
                        rule = rule with { Value = new PathExpr(scope.PathFromRule()) };
                        break;
                }
                return Normalize(rule);
            });
        }
        catch (RefusedException refused)
        {
            return new EditResult(definition, Problem: refused.Problem);
        }
    }

    /// <summary>A blank rule for a target node that has none: a constant element or attribute, or an empty container.</summary>
    public EditResult AddRule(MappingDefinition definition, SchemaNode targetNode)
    {
        try
        {
            var targetStack = StackOf(target, targetNode) ?? throw Refuse(MappingDiagnosticCodes.UnknownEditTarget, $"'{targetNode.Path}' is not in the target schema.");
            if (Repeats(targetNode))
            {
                throw Refuse(MappingDiagnosticCodes.DropNotSupported, $"'{targetNode.Name}' repeats: drag a source node that repeats onto it, so the rule knows what to repeat over.");
            }
            var node = targetNode.Kind == SchemaNodeKind.Attribute ? RuleNode.Attribute : targetNode.Children.Count > 0 ? RuleNode.Container : RuleNode.Element;
            return Place(definition, targetStack, null, (existing, name, id, _) =>
                existing is not null
                    ? existing
                    : Normalize(new MappingRule(id, name, node) { Value = node == RuleNode.Container ? null : new ConstExpr("") }));
        }
        catch (RefusedException refused)
        {
            return new EditResult(definition, Problem: refused.Problem);
        }
    }

    // ---- change one rule ----------------------------------------------------------------------------------------

    /// <summary>Applies a change to one rule. The id cannot change. No other checking: the mapping validator reports mistakes.</summary>
    public EditResult UpdateRule(MappingDefinition definition, string ruleId, Func<MappingRule, MappingRule> change)
    {
        var found = false;
        var rules = Replace(definition.Rules, ruleId, rule =>
        {
            found = true;
            return change(rule) with { Id = rule.Id };
        });
        return found
            ? new EditResult(definition with { Rules = rules }, ruleId)
            : new EditResult(definition, Problem: NoSuchRule(ruleId));
    }

    public EditResult SetValue(MappingDefinition definition, string ruleId, ValueExpr? value) =>
        UpdateRule(definition, ruleId, rule => rule with { Value = value });

    /// <summary>Changes the node type and fixes the fields that go with it, so the rule stays valid against the mapping schema.</summary>
    public EditResult SetNodeType(MappingDefinition definition, string ruleId, RuleNode node) =>
        UpdateRule(definition, ruleId, rule =>
        {
            var name = rule.Target.TrimStart('@');
            return Normalize(rule with { Node = node, Target = node == RuleNode.Attribute ? "@" + name : name });
        });

    /// <summary>Removes a rule and the rules under it, and any XSLT override for them.</summary>
    public EditResult RemoveRule(MappingDefinition definition, string ruleId)
    {
        var removed = new List<string>();
        var rules = Remove(definition.Rules, ruleId, removed);
        return removed.Count == 0
            ? new EditResult(definition, Problem: NoSuchRule(ruleId))
            : new EditResult(definition with { Rules = rules, Overrides = [.. definition.Overrides.Where(o => !removed.Contains(o.RuleId))] });
    }

    // ---- where a rule goes --------------------------------------------------------------------------------------

    /// <summary>What a rule's source paths are relative to, for the rule being placed.</summary>
    private sealed class Scope(Func<string> fromParent, Func<string> fromRule)
    {
        public string PathFromParent() => fromParent();
        public string PathFromRule() => fromRule();
    }

    private delegate MappingRule Leaf(MappingRule? existing, string targetName, string newId, Scope scope);

    private EditResult Place(MappingDefinition input, IReadOnlyList<SchemaNode> targetStack, IReadOnlyList<SchemaNode>? sourceStack, Leaf leaf)
    {
        var definition = EnsureRoot(EnsureNamespaces(input, sourceStack ?? [], targetStack));
        var sourceResolver = new SchemaPathResolver(source, definition.Source.Namespaces);
        var targetResolver = new SchemaPathResolver(target, definition.Target.Namespaces);
        var index = BuildIndex(definition, sourceResolver, targetResolver);

        // The source context the new rule sits in: that of the deepest rule that already exists above it.
        IReadOnlyList<SchemaNode>? parentSource = SchemaPathResolver.Document;
        for (var depth = targetStack.Count - 1; depth >= 1; depth--)
        {
            var above = index.FirstOrDefault(e => e.Target is not null && SameStack(e.Target, targetStack.Take(depth).ToList()));
            if (above is not null)
            {
                parentSource = above.Source;
                if (parentSource is null)
                {
                    throw Refuse(MappingDiagnosticCodes.ContextUnresolved,
                        $"The context of rule '{above.Rule.Id}' cannot be resolved, so a path under it cannot be built. Fix its context in the inspector first.");
                }
                break;
            }
        }

        var existingEntry = index.FirstOrDefault(e => e.Target is not null && SameStack(e.Target, targetStack));
        var createdIds = new HashSet<string>(StringComparer.Ordinal);
        string? leafId = null;

        IReadOnlyList<MappingRule> Descend(IReadOnlyList<MappingRule> siblings, IReadOnlyList<SchemaNode> parent, int depth)
        {
            var wanted = targetStack.Take(depth + 1).ToList();
            var at = siblings.ToList().FindIndex(r => targetResolver.Resolve(parent, r.Target) is { Resolution: PathResolution.Found } found && SameStack(found.Stack, wanted));
            var existing = at >= 0 ? siblings[at] : null;
            var node = wanted[^1];
            var name = TargetName(node, definition.Target.Namespaces);
            var names = wanted.Select(n => n.Name);
            MappingRule updated;
            if (depth == targetStack.Count - 1)
            {
                var id = existing?.Id ?? RuleIds.Next(definition, names, createdIds);
                var scope = new Scope(
                    () => PathTo(sourceResolver, parentSource, sourceStack!, definition),
                    () => PathTo(sourceResolver, existingEntry is null ? parentSource : existingEntry.Source, sourceStack!, definition));
                updated = leaf(existing, name, id, scope);
                leafId = id;
            }
            else
            {
                if (existing is not null && existing.Node is not (RuleNode.Container or RuleNode.Repeat))
                {
                    throw Refuse(MappingDiagnosticCodes.DropNotSupported,
                        $"Rule '{existing.Id}' for '{node.Name}' is an {existing.Node.ToString().ToLowerInvariant()} rule and cannot hold other rules. Change it to a container first.");
                }
                var container = existing ?? new MappingRule(RuleIds.Next(definition, names, createdIds), name, RuleNode.Container, Children: []);
                updated = container with { Children = Descend(container.Children ?? [], wanted, depth + 1) };
            }

            if (at >= 0)
            {
                return [.. siblings.Take(at), updated, .. siblings.Skip(at + 1)];
            }
            var position = InsertPosition(siblings, parent, node, targetResolver);
            return [.. siblings.Take(position), updated, .. siblings.Skip(position)];
        }

        var rules = Descend(definition.Rules, SchemaPathResolver.Document, 0);
        return new EditResult(definition with { Rules = rules }, leafId);
    }

    /// <summary>Children go in target schema order, attributes first, so the output is valid against an xs:sequence.</summary>
    private int InsertPosition(IReadOnlyList<MappingRule> siblings, IReadOnlyList<SchemaNode> parent, SchemaNode node, SchemaPathResolver targetResolver)
    {
        var wanted = OrderKey(parent, node);
        for (var i = 0; i < siblings.Count; i++)
        {
            var found = targetResolver.Resolve(parent, siblings[i].Target);
            var key = found.Resolution == PathResolution.Found ? OrderKey(parent, found.Stack[^1]) : (2, 0);
            if (key.CompareTo(wanted) > 0)
            {
                return i;
            }
        }
        return siblings.Count;
    }

    private (int Group, int Index) OrderKey(IReadOnlyList<SchemaNode> parent, SchemaNode node)
    {
        IReadOnlyList<SchemaNode> peers = parent.Count == 0 ? [target.Root] : parent[^1].Children;
        var at = peers.ToList().FindIndex(c => c.Kind == node.Kind && c.Path == node.Path);
        return (node.Kind == SchemaNodeKind.Attribute ? 0 : 1, at < 0 ? int.MaxValue : at);
    }

    // ---- paths --------------------------------------------------------------------------------------------------

    private static string PathTo(SchemaPathResolver resolver, IReadOnlyList<SchemaNode>? context, IReadOnlyList<SchemaNode> node, MappingDefinition definition)
    {
        if (context is null)
        {
            throw Refuse(MappingDiagnosticCodes.ContextUnresolved, "The source context of this rule cannot be resolved, so a path cannot be built. Fix its context in the inspector first.");
        }
        var common = 0;
        while (common < context.Count && common < node.Count && context[common].Path == node[common].Path && context[common].Kind == node[common].Kind)
        {
            common++;
        }
        var steps = Enumerable.Repeat("..", context.Count - common).Concat(node.Skip(common).Select(n => StepName(n, definition.Source.Namespaces))).ToList();
        var path = steps.Count == 0 ? "." : string.Join('/', steps);

        // The path must lead back to the same node; if it does not, say so instead of writing a wrong mapping.
        var back = resolver.Resolve(context, path);
        if (back.Resolution != PathResolution.Found || back.Stack.Count != node.Count || back.Stack[^1].Path != node[^1].Path)
        {
            throw Refuse(MappingDiagnosticCodes.DropNotSupported, $"A path from the current source context to '{node[^1].Path}' could not be built.");
        }
        return path;
    }

    private static string StepName(SchemaNode node, IReadOnlyDictionary<string, string> prefixes) =>
        (node.Kind == SchemaNodeKind.Attribute ? "@" : "") + QualifiedName(node, prefixes);

    private static string QualifiedName(SchemaNode node, IReadOnlyDictionary<string, string> prefixes)
    {
        if (string.IsNullOrEmpty(node.NamespaceUri))
        {
            return node.Name;
        }
        var prefix = prefixes.FirstOrDefault(p => p.Value == node.NamespaceUri).Key;
        return string.IsNullOrEmpty(prefix) ? node.Name : prefix + ":" + node.Name;
    }

    private static string TargetName(SchemaNode node, IReadOnlyDictionary<string, string> prefixes) =>
        StepName(node, prefixes);

    /// <summary>Declares the namespaces the new rule needs, under a prefix that does not clash with the other side.</summary>
    private MappingDefinition EnsureNamespaces(MappingDefinition definition, IEnumerable<SchemaNode> sourceNodes, IEnumerable<SchemaNode> targetNodes)
    {
        var sourceTable = definition.Source.Namespaces.ToDictionary(p => p.Key, p => p.Value);
        var targetTable = definition.Target.Namespaces.ToDictionary(p => p.Key, p => p.Value);
        var rootNeeded = definition.Rules.Count == 0 ? new[] { source.Root } : [];
        foreach (var node in sourceNodes.Concat(rootNeeded))
        {
            Declare(sourceTable, targetTable, source, node.NamespaceUri);
        }
        foreach (var node in targetNodes)
        {
            Declare(targetTable, sourceTable, target, node.NamespaceUri);
        }
        return definition with
        {
            Source = definition.Source with { Namespaces = sourceTable },
            Target = definition.Target with { Namespaces = targetTable },
        };
    }

    private static void Declare(Dictionary<string, string> table, Dictionary<string, string> other, SchemaModel model, string? uri)
    {
        if (string.IsNullOrEmpty(uri) || table.ContainsValue(uri))
        {
            return;
        }
        var preferred = model.Namespaces.FirstOrDefault(p => p.Value == uri && p.Key.Length > 0).Key ?? "ns";
        var prefix = preferred;
        for (var n = 2; table.ContainsKey(prefix) || (other.TryGetValue(prefix, out var used) && used != uri); n++)
        {
            prefix = preferred + n;
        }
        table[prefix] = uri;
    }

    /// <summary>A mapping with no rules gets its root container first, with the source root as context, like a new mapping does.</summary>
    private MappingDefinition EnsureRoot(MappingDefinition definition)
    {
        if (definition.Rules.Count > 0)
        {
            return definition;
        }
        var root = new MappingRule(RuleIds.Next(definition, [target.Root.Name]), TargetName(target.Root, definition.Target.Namespaces), RuleNode.Container,
            Context: "/" + QualifiedName(source.Root, definition.Source.Namespaces), Children: []);
        return definition with { Rules = [root] };
    }

    // ---- what kind of rule a drop makes -------------------------------------------------------------------------

    private sealed record Plan(RuleNode Node, bool SimpleItems);

    private static Plan Classify(SchemaNode sourceNode, SchemaNode targetNode)
    {
        var targetIsAttribute = targetNode.Kind == SchemaNodeKind.Attribute;
        var sourceLeaf = sourceNode.Children.Count == 0;
        var targetLeaf = targetNode.Children.Count == 0;

        if (!targetIsAttribute && Repeats(targetNode))
        {
            if (sourceLeaf != targetLeaf)
            {
                throw Refuse(MappingDiagnosticCodes.DropNotSupported, targetLeaf
                    ? $"'{targetNode.Name}' holds a value, but '{sourceNode.Name}' has child nodes. Drop one of its children instead."
                    : $"'{targetNode.Name}' has child nodes, but '{sourceNode.Name}' holds a value. Drop a node that has children.");
            }
            // One side repeating and the other not is allowed here: a single source node gives a list of one item.
            return new Plan(RuleNode.Repeat, targetLeaf);
        }

        if (Repeats(sourceNode))
        {
            throw Refuse(MappingDiagnosticCodes.DropCardinality,
                $"'{sourceNode.Name}' can occur more than once, but '{targetNode.Name}' occurs at most once. Map it onto a target that repeats, or set the path by hand in the inspector to choose which one to take.");
        }
        if (targetIsAttribute || targetLeaf)
        {
            if (!sourceLeaf)
            {
                throw Refuse(MappingDiagnosticCodes.DropNotSupported, $"'{sourceNode.Name}' has child nodes, but '{targetNode.Name}' holds a single value. Drop one of its children instead.");
            }
            return new Plan(targetIsAttribute ? RuleNode.Attribute : RuleNode.Element, false);
        }
        if (sourceLeaf)
        {
            throw Refuse(MappingDiagnosticCodes.DropNotSupported, $"'{targetNode.Name}' has child nodes, but '{sourceNode.Name}' holds a single value. Drop a node that has children.");
        }
        return new Plan(RuleNode.Container, false);
    }

    private static bool Repeats(SchemaNode node) => node.Kind == SchemaNodeKind.Element && (node.MaxOccurs is null || node.MaxOccurs > 1);

    // ---- rule shape ---------------------------------------------------------------------------------------------

    /// <summary>Sets the fields a node type needs and clears those it cannot have, so the rule is valid against the mapping schema.</summary>
    private static MappingRule Normalize(MappingRule rule) => rule.Node switch
    {
        RuleNode.Element or RuleNode.Attribute => rule with { Value = rule.Value ?? new ConstExpr(""), Children = null, ForEach = null, Sort = null },
        RuleNode.Container => rule with { Value = null, Children = rule.Children ?? [], ForEach = null, Sort = null },
        _ => rule with { ForEach = string.IsNullOrWhiteSpace(rule.ForEach) ? "." : rule.ForEach, Children = rule.Children ?? (rule.Value is null ? [] : null) },
    };

    // ---- the rule index and tree helpers ------------------------------------------------------------------------

    private sealed record Entry(MappingRule Rule, IReadOnlyList<SchemaNode>? Target, IReadOnlyList<SchemaNode>? Source);

    private static List<Entry> BuildIndex(MappingDefinition definition, SchemaPathResolver sourceResolver, SchemaPathResolver targetResolver)
    {
        var entries = new List<Entry>();
        void Walk(IReadOnlyList<MappingRule> rules, IReadOnlyList<SchemaNode>? parentTarget, IReadOnlyList<SchemaNode>? parentSource)
        {
            foreach (var rule in rules)
            {
                var found = parentTarget is null ? null : targetResolver.Resolve(parentTarget, rule.Target);
                var targetStack = found is { Resolution: PathResolution.Found } ? found.Stack : null;
                var sourceStack = RuleContexts.Effective(sourceResolver, parentSource, rule);
                entries.Add(new Entry(rule, targetStack, sourceStack));
                Walk(rule.Children ?? [], targetStack, sourceStack);
            }
        }
        Walk(definition.Rules, SchemaPathResolver.Document, SchemaPathResolver.Document);
        return entries;
    }

    private static IReadOnlyList<MappingRule> Replace(IReadOnlyList<MappingRule> rules, string id, Func<MappingRule, MappingRule> change) =>
        [.. rules.Select(rule => rule.Id == id
            ? change(rule)
            : rule.Children is { Count: > 0 } ? rule with { Children = Replace(rule.Children, id, change) } : rule)];

    private static IReadOnlyList<MappingRule> Remove(IReadOnlyList<MappingRule> rules, string id, List<string> removed)
    {
        var kept = new List<MappingRule>();
        foreach (var rule in rules)
        {
            if (rule.Id == id)
            {
                removed.AddRange(RuleIds.All([rule]).Select(r => r.Id));
                continue;
            }
            kept.Add(rule.Children is { Count: > 0 } ? rule with { Children = Remove(rule.Children, id, removed) } : rule);
        }
        return kept;
    }

    public static IReadOnlyList<SchemaNode>? StackOf(SchemaModel model, SchemaNode node)
    {
        var stack = new List<SchemaNode>();
        bool Find(SchemaNode current)
        {
            stack.Add(current);
            if (current.Kind == node.Kind && current.Path == node.Path)
            {
                return true;
            }
            if (current.Children.Any(Find))
            {
                return true;
            }
            stack.RemoveAt(stack.Count - 1);
            return false;
        }
        return Find(model.Root) ? stack : null;
    }

    private static bool SameStack(IReadOnlyList<SchemaNode> a, IReadOnlyList<SchemaNode> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Kind == p.Second.Kind && p.First.Path == p.Second.Path);

    private static Diagnostic NoSuchRule(string id) =>
        new(Severity.Error, MappingDiagnosticCodes.UnknownEditTarget, $"The mapping has no rule '{id}'.");

    private static RefusedException Refuse(string code, string message) =>
        new(new Diagnostic(Severity.Error, code, message));

    private sealed class RefusedException(Diagnostic problem) : Exception(problem.Message)
    {
        public Diagnostic Problem { get; } = problem;
    }
}
