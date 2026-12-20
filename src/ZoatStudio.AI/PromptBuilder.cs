using System.Text;
using System.Text.Json;
using Microsoft.Extensions.AI;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Schema;

namespace ZoatStudio.AI;

/// <summary>Fills the versioned prompt resource. The version goes into every AI log entry.</summary>
internal static class PromptBuilder
{
    public const string AnalysisVersion = "mapping-analysis.v1";

    /// <summary>Signatures shown to the model. A test keeps the names equal to the validator's function list.</summary>
    public static readonly IReadOnlyDictionary<string, string> FunctionSignatures = new Dictionary<string, string>
    {
        ["upper"] = "upper(text)",
        ["lower"] = "lower(text)",
        ["trim"] = "trim(text)",
        ["substring"] = "substring(text, start, length?)",
        ["replace"] = "replace(text, search, replacement)",
        ["padLeft"] = "padLeft(text, width, padCharacter)",
        ["formatNumber"] = "formatNumber(number, picture)",
        ["round"] = "round(number, places?)",
        ["formatDate"] = "formatDate(date, pattern)",
        ["default"] = "default(value, fallback)",
    };

    private const string UserMarker = "\n# User\n";

    public static IReadOnlyList<ChatMessage> BuildAnalysis(
        SchemaModel source, SchemaModel target, MappingAnalysisOptions options,
        IReadOnlyDictionary<string, string> sourceNamespaces, IReadOnlyDictionary<string, string> targetNamespaces)
    {
        var template = EmbeddedText.Read("Prompts/mapping-analysis.v1.md");
        var split = template.IndexOf(UserMarker, StringComparison.Ordinal);
        var system = template[..split].Replace("# System\n", "", StringComparison.Ordinal).Trim();
        var user = template[(split + UserMarker.Length)..].Trim();

        var is10 = options.Definition.Output.XsltVersion == XsltVersion.V1_0;
        var approved = ApprovedRules(options.Definition.Rules);
        var rejected = RulePaths.Walk(options.Definition.Rules).Where(r => r.Rule.Status == RuleStatus.Rejected).Select(r => r.Path).ToList();

        system = Fill(system, new()
        {
            ["functions"] = string.Join(", ", FunctionSignatures.Values),
            ["xsltVersion"] = is10 ? "1.0" : "2.0",
            ["versionNotes"] = is10
                ? " In XSLT 1.0, every argument of replace, padLeft, formatNumber, round and formatDate except the first must be a `const`; formatDate patterns are limited to yyyy-MM-dd, dd/MM/yyyy and MM/dd/yyyy; there are no regular expressions."
                : "",
        });
        user = Fill(user, new()
        {
            ["sourceOutline"] = SchemaOutlineWriter.Write(source, options.ShareSampleValues).TrimEnd(),
            ["targetOutline"] = SchemaOutlineWriter.Write(target, options.ShareSampleValues).TrimEnd(),
            ["namespaces"] = Namespaces(sourceNamespaces, targetNamespaces),
            ["approvedRules"] = JsonSerializer.Serialize(approved, MappingJson.Options),
            ["rejectedPaths"] = rejected.Count == 0 ? "(none)" : string.Join("\n", rejected.Select(p => "- " + p)),
            ["hints"] = options.Hints.Count == 0 ? "(none)" : string.Join("\n", options.Hints.Select(h => "- " + h)),
        });

        return [new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, user)];
    }

    /// <summary>Approved rules, with their ancestors when only a descendant is approved. Suggested rules are left out: they are replaced.</summary>
    private static List<MappingRule> ApprovedRules(IReadOnlyList<MappingRule> rules)
    {
        var result = new List<MappingRule>();
        foreach (var rule in rules)
        {
            var children = ApprovedRules(rule.Children ?? []);
            if (rule.Status == RuleStatus.Approved || children.Count > 0)
            {
                result.Add(rule with { Children = rule.Children is null ? null : children });
            }
        }
        return result;
    }

    private static string Namespaces(IReadOnlyDictionary<string, string> source, IReadOnlyDictionary<string, string> target)
    {
        var builder = new StringBuilder();
        foreach (var (label, map) in new[] { ("Source", source), ("Target", target) })
        {
            builder.Append(label).Append(": ");
            builder.AppendLine(map.Count == 0 ? "(no namespaces)" : string.Join(", ", map.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} = {p.Value}")));
        }
        return builder.ToString().TrimEnd();
    }

    private static string Fill(string text, Dictionary<string, string> values)
    {
        foreach (var (key, value) in values)
        {
            text = text.Replace("{{" + key + "}}", value, StringComparison.Ordinal);
        }
        return text;
    }
}
