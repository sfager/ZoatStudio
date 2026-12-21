using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Mapping;

/// <summary>
/// One line of the rule tree: a target schema node and the rules that write to it. <see cref="Schema"/> is null for a rule whose
/// target does not exist in the target schema; such a rule is still shown so it can be selected, fixed or removed.
/// </summary>
public sealed record RuleTreeNode(string Key, SchemaNode? Schema, IReadOnlyList<MappingRule> Rules, IReadOnlyList<RuleTreeNode> Children)
{
    public bool IsMapped => Rules.Count > 0;
}

/// <summary>Annotates the target schema tree with the rules of a mapping, so unmapped nodes are visible as places to drop onto.</summary>
public static class RuleTreeBuilder
{
    public static IReadOnlyList<RuleTreeNode> Build(MappingDefinition definition, SchemaModel target)
    {
        var resolver = new SchemaPathResolver(target, definition.Target.Namespaces);
        return Level(resolver, SchemaPathResolver.Document, [target.Root], definition.Rules);
    }

    private static List<RuleTreeNode> Level(SchemaPathResolver resolver, IReadOnlyList<SchemaNode> parent, IReadOnlyList<SchemaNode> schemaChildren, IEnumerable<MappingRule> rules)
    {
        var remaining = rules.ToList();
        var nodes = new List<RuleTreeNode>();
        foreach (var child in schemaChildren)
        {
            var stack = parent.Append(child).ToList();
            var matching = remaining.Where(rule =>
                resolver.Resolve(parent, rule.Target) is { Resolution: PathResolution.Found } found
                && found.Stack.Count == stack.Count && found.Stack[^1].Path == child.Path && found.Stack[^1].Kind == child.Kind).ToList();
            remaining.RemoveAll(matching.Contains);
            var below = Level(resolver, stack, child.Children, matching.SelectMany(r => r.Children ?? []));
            nodes.Add(new RuleTreeNode(child.Kind + ":" + child.Path, child, matching, below));
        }
        nodes.AddRange(remaining.Select(Orphan));
        return nodes;
    }

    private static RuleTreeNode Orphan(MappingRule rule) =>
        new("orphan:" + rule.Id, null, [rule], [.. (rule.Children ?? []).Select(Orphan)]);
}
