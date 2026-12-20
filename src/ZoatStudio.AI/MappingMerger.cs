using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.AI;

/// <summary>
/// Merges the model's suggestions into an existing definition. Rules are matched by what they write (their target path), never by id.
/// <list type="bullet">
/// <item>Approved rules and user rules are kept exactly as they are; a suggestion for a target they cover is dropped.</item>
/// <item>Rejected rules stay rejected and the target is not proposed again.</item>
/// <item>Earlier AI suggestions are replaced, except a container that still holds a kept rule, or that has an override.</item>
/// <item>New rules are placed in target schema order, because the generated output must follow it.</item>
/// </list>
/// </summary>
public static class MappingMerger
{
    public static MappingDefinition Merge(
        MappingDefinition existing,
        IReadOnlyList<MappingRule> proposed,
        IEnumerable<string> unmappedSource,
        IEnumerable<string> unmappedTarget,
        SchemaModel target)
    {
        var overridden = existing.Overrides.Select(o => o.RuleId).ToHashSet(StringComparer.Ordinal);
        var kept = Strip(existing.Rules, overridden);
        var used = new HashSet<string>(RulePaths.Walk(kept).Select(r => r.Rule.Id), StringComparer.Ordinal);
        foreach (var id in overridden)
        {
            used.Add(id);
        }

        var merged = MergeLevel(kept, proposed, [target.Root], used);
        return existing with
        {
            Rules = merged,
            Unmapped = new UnmappedPaths(Union(existing.Unmapped.Source, unmappedSource), Union(existing.Unmapped.Target, unmappedTarget)),
        };
    }

    /// <summary>Removes earlier AI suggestions, keeping any that still hold a kept rule or have an override.</summary>
    private static List<MappingRule> Strip(IReadOnlyList<MappingRule> rules, HashSet<string> overridden)
    {
        var result = new List<MappingRule>();
        foreach (var rule in rules)
        {
            var children = rule.Children is null ? null : Strip(rule.Children, overridden);
            var replaceable = rule.Status == RuleStatus.Suggested && rule.Origin == RuleOrigin.Ai && !overridden.Contains(rule.Id);
            if (replaceable && (children is null || children.Count == 0))
            {
                continue;
            }
            result.Add(children is null ? rule : rule with { Children = children });
        }
        return result;
    }

    private static List<MappingRule> MergeLevel(
        List<MappingRule> existing, IReadOnlyList<MappingRule> proposed, IReadOnlyList<SchemaNode> schemaSiblings, HashSet<string> used)
    {
        var result = new List<MappingRule>(existing);
        var added = false;

        foreach (var suggestion in proposed)
        {
            var index = result.FindIndex(r => SameTarget(r, suggestion));
            if (index < 0)
            {
                result.Add(Reid(suggestion, used));
                added = true;
                continue;
            }

            var current = result[index];
            if (current.Status == RuleStatus.Rejected)
            {
                continue;
            }
            var bothHaveChildren = current.Node is RuleNode.Container or RuleNode.Repeat && suggestion.Node is RuleNode.Container or RuleNode.Repeat;
            if (!bothHaveChildren)
            {
                continue;   // an approved or user element or attribute already covers this target
            }

            var shell = current.Status == RuleStatus.Suggested && current.Origin == RuleOrigin.Ai;
            var schemaNode = FindNode(schemaSiblings, suggestion);
            var children = MergeLevel(
                [.. current.Children ?? []], suggestion.Children ?? [], schemaNode?.Children ?? [], used);
            result[index] = shell
                ? suggestion with { Id = current.Id, Children = children }
                : current with { Children = children };
        }

        return added || result.Count != existing.Count ? Order(result, schemaSiblings) : result;
    }

    private static MappingRule Reid(MappingRule rule, HashSet<string> used)
    {
        var id = rule.Id;
        for (var n = 2; used.Contains(id); n++)
        {
            id = rule.Id + "-" + n;
        }
        used.Add(id);
        return rule with { Id = id, Children = rule.Children?.Select(c => Reid(c, used)).ToList() };
    }

    /// <summary>Stable sort into target schema order. Targets the schema does not list keep their place after the listed ones.</summary>
    private static List<MappingRule> Order(List<MappingRule> rules, IReadOnlyList<SchemaNode> schemaSiblings)
    {
        int Rank(MappingRule rule)
        {
            var i = IndexOf(schemaSiblings, rule);
            return i < 0 ? int.MaxValue : i;
        }
        return rules.Select((r, i) => (Rule: r, Rank: Rank(r), Position: i))
                    .OrderBy(x => x.Rank).ThenBy(x => x.Position)
                    .Select(x => x.Rule).ToList();
    }

    private static bool SameTarget(MappingRule a, MappingRule b) =>
        string.Equals(a.Target, b.Target, StringComparison.Ordinal);

    private static int IndexOf(IReadOnlyList<SchemaNode> siblings, MappingRule rule)
    {
        var attribute = rule.Target.StartsWith('@');
        var name = RulePaths.LocalName(rule.Target);
        for (var i = 0; i < siblings.Count; i++)
        {
            if ((siblings[i].Kind == SchemaNodeKind.Attribute) == attribute && siblings[i].Name == name)
            {
                return i;
            }
        }
        return -1;
    }

    private static SchemaNode? FindNode(IReadOnlyList<SchemaNode> siblings, MappingRule rule)
    {
        var i = IndexOf(siblings, rule);
        return i < 0 ? null : siblings[i];
    }

    private static List<string> Union(IReadOnlyList<string> existing, IEnumerable<string> added)
    {
        var result = new List<string>(existing);
        foreach (var path in added)
        {
            if (!result.Contains(path, StringComparer.Ordinal))
            {
                result.Add(path);
            }
        }
        return result;
    }
}
