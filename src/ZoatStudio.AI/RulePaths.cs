using System.Text;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.AI;

/// <summary>Helpers that identify rules by where they write, not by id: the chain of target names from the root, such as /Person/Location/City.</summary>
internal static class RulePaths
{
    public static IEnumerable<(MappingRule Rule, string Path)> Walk(IEnumerable<MappingRule> rules, string parent = "")
    {
        foreach (var rule in rules)
        {
            var path = parent + "/" + rule.Target;
            yield return (rule, path);
            foreach (var child in Walk(rule.Children ?? [], path))
            {
                yield return child;
            }
        }
    }

    /// <summary>A rule id that is a valid XML name: "ai-" and the lower-cased target path with other characters turned into dashes.</summary>
    public static string Slug(string path)
    {
        var builder = new StringBuilder("ai");
        var lastDash = false;
        builder.Append('-');
        lastDash = true;
        foreach (var c in path)
        {
            if (char.IsAsciiLetterOrDigit(c))
            {
                builder.Append(char.ToLowerInvariant(c));
                lastDash = false;
            }
            else if (!lastDash)
            {
                builder.Append('-');
                lastDash = true;
            }
        }
        return builder.ToString().TrimEnd('-');
    }

    public static string LocalName(string target)
    {
        var name = target.TrimStart('@');
        var colon = name.IndexOf(':');
        return colon < 0 ? name : name[(colon + 1)..];
    }
}
