using System.Text;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

/// <summary>Rule ids for rules the editor creates: "r-" and the target path in lower case, made unique. Always a valid XML name.</summary>
public static class RuleIds
{
    public static string Next(MappingDefinition definition, IEnumerable<string> targetPathNames, ISet<string>? alsoUsed = null)
    {
        var used = new HashSet<string>(All(definition.Rules).Select(r => r.Id), StringComparer.Ordinal);
        used.UnionWith(alsoUsed ?? new HashSet<string>());
        var builder = new StringBuilder("r");
        foreach (var name in targetPathNames)
        {
            var slug = new string(name.TrimStart('@').Select(c => char.IsAsciiLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()).Trim('-');
            if (slug.Length > 0)
            {
                builder.Append('-').Append(slug);
            }
        }
        var baseId = builder.ToString();
        var id = baseId;
        for (var n = 2; !used.Add(id); n++)
        {
            id = $"{baseId}-{n}";
        }
        alsoUsed?.Add(id);
        return id;
    }

    public static IEnumerable<MappingRule> All(IEnumerable<MappingRule> rules)
    {
        foreach (var rule in rules)
        {
            yield return rule;
            foreach (var child in All(rule.Children ?? []))
            {
                yield return child;
            }
        }
    }
}
