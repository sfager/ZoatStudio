using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Mapping;

/// <summary>
/// How a rule changes the source context for its children and values. The validator and the editor both use this, so they
/// cannot disagree about which path counts.
/// </summary>
public static class RuleContexts
{
    /// <summary>The path that sets the rule's source node: forEach for a repeat rule, context for the others. Null when the rule has none.</summary>
    public static string? ContextPath(MappingRule rule) => rule.Node == RuleNode.Repeat ? rule.ForEach : rule.Context;

    /// <summary>
    /// The source node chain that the rule's value paths and children are relative to. The parent's chain when the rule sets no
    /// path; null when the path cannot be resolved (it has predicates, or does not exist).
    /// </summary>
    public static IReadOnlyList<SchemaNode>? Effective(SchemaPathResolver source, IReadOnlyList<SchemaNode>? parent, MappingRule rule)
    {
        if (parent is null)
        {
            return null;
        }
        if (ContextPath(rule) is not { } path || string.IsNullOrWhiteSpace(path))
        {
            return parent;
        }
        var result = source.Resolve(parent, path);
        return result.Resolution == PathResolution.Found ? result.Stack : null;
    }
}
