using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

/// <summary>Which part of the rule tree to show.</summary>
public enum RuleFilter
{
    /// <summary>Everything.</summary>
    All,

    /// <summary>Target nodes that no rule writes to (places to drop onto).</summary>
    Unmapped,

    /// <summary>Nodes with a rule that still waits for review.</summary>
    Suggested,

    /// <summary>Nodes with a rule that the validator reported something about.</summary>
    WithDiagnostics,
}

/// <summary>
/// Narrows the rule tree to what a filter asks for. A node that matches is kept together with the nodes above it, so the person
/// still sees where it sits; nodes that only lead to a match are not themselves counted as matches.
/// </summary>
public static class RuleTreeFilter
{
    /// <param name="nodes">The whole rule tree.</param>
    /// <param name="filter">What to keep.</param>
    /// <param name="ruleIdsWithDiagnostics">Ids of the rules the validator reported on; used by <see cref="RuleFilter.WithDiagnostics"/>.</param>
    public static IReadOnlyList<RuleTreeNode> Apply(IReadOnlyList<RuleTreeNode> nodes, RuleFilter filter, IReadOnlySet<string> ruleIdsWithDiagnostics) =>
        filter == RuleFilter.All ? nodes : Prune(nodes, filter, ruleIdsWithDiagnostics);

    /// <summary>How many nodes match the filter (the number shown on the filter button).</summary>
    public static int Count(IReadOnlyList<RuleTreeNode> nodes, RuleFilter filter, IReadOnlySet<string> ruleIdsWithDiagnostics) =>
        nodes.Sum(node => (filter == RuleFilter.All || Matches(node, filter, ruleIdsWithDiagnostics) ? 1 : 0) + Count(node.Children, filter, ruleIdsWithDiagnostics));

    public static bool Matches(RuleTreeNode node, RuleFilter filter, IReadOnlySet<string> ruleIdsWithDiagnostics) => filter switch
    {
        RuleFilter.All => true,
        RuleFilter.Unmapped => node.Schema is not null && !node.IsMapped,
        RuleFilter.Suggested => node.Rules.Any(r => r.Status == RuleStatus.Suggested),
        RuleFilter.WithDiagnostics => node.Rules.Any(r => ruleIdsWithDiagnostics.Contains(r.Id)),
        _ => false,
    };

    private static List<RuleTreeNode> Prune(IReadOnlyList<RuleTreeNode> nodes, RuleFilter filter, IReadOnlySet<string> withDiagnostics)
    {
        var kept = new List<RuleTreeNode>();
        foreach (var node in nodes)
        {
            var children = Prune(node.Children, filter, withDiagnostics);
            if (children.Count > 0 || Matches(node, filter, withDiagnostics))
            {
                kept.Add(node with { Children = children });
            }
        }
        return kept;
    }
}
