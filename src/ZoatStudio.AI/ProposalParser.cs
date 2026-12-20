using System.Text.Json;
using System.Text.Json.Nodes;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.AI;

internal sealed record UnmappedNote(string Path, string? Reason = null);

internal sealed record Proposal(
    IReadOnlyList<MappingRule> Rules,
    IReadOnlyList<UnmappedNote> UnmappedSource,
    IReadOnlyList<UnmappedNote> UnmappedTarget,
    IReadOnlyList<string> Questions);

/// <summary>
/// Reads the model's reply defensively: strips code fences and prose, tolerates the habit of sending id, status and origin
/// (code overwrites them), clamps confidence, then checks the result against the proposal schema.
/// </summary>
internal static class ProposalParser
{
    private sealed record Dto(
        IReadOnlyList<MappingRule>? Rules,
        IReadOnlyList<UnmappedNote>? UnmappedSource,
        IReadOnlyList<UnmappedNote>? UnmappedTarget,
        IReadOnlyList<string>? Questions);

    /// <returns>The proposal, or an error message fit to quote back to the model in a repair request.</returns>
    public static (Proposal? Proposal, string? Error) Parse(string reply, IJsonSchemaValidator validator, string? targetRoot = null)
    {
        var json = ExtractJson(reply);
        if (json is null)
        {
            return (null, "The reply contains no JSON object.");
        }

        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json);
        }
        catch (JsonException ex)
        {
            return (null, "The reply is not valid JSON: " + ex.Message);
        }
        if (node is not JsonObject root)
        {
            return (null, "The reply must be a JSON object.");
        }

        Normalize(root);

        var violations = validator.Validate(root, ProposalSchema.Json, AiDiagnosticCodes.UnusableReply);
        if (violations.Count > 0)
        {
            var shown = violations.Take(8).Select(d => $"{d.Location?.Path ?? "/"}: {d.Message}");
            return (null, "The reply does not match the contract:\n" + string.Join("\n", shown));
        }

        try
        {
            var dto = root.Deserialize<Dto>(MappingJson.Options)!;
            var rules = dto.Rules ?? [];
            if (StructureProblem(rules, targetRoot) is { } problem)
            {
                return (null, problem);
            }
            return (new Proposal(rules, dto.UnmappedSource ?? [], dto.UnmappedTarget ?? [], dto.Questions ?? []), null);
        }
        catch (JsonException ex)
        {
            return (null, "The reply could not be read: " + ex.Message);
        }
    }

    /// <summary>
    /// A mistake models make often: a flat list instead of one root container with nested children. The model can fix it
    /// when told, so it is reported like a parse error and triggers the repair request.
    /// </summary>
    private static string? StructureProblem(IReadOnlyList<MappingRule> rules, string? targetRoot)
    {
        var rootName = targetRoot is null ? "the target root element" : $"'{targetRoot}'";
        if (rules.Count != 1)
        {
            return $"\"rules\" must contain exactly one rule: a container for {rootName}. Put every other rule inside the \"children\" of its parent, nested to mirror the target document. You sent {rules.Count} top-level rules.";
        }
        if (rules[0].Node != RuleNode.Container)
        {
            return $"The one top-level rule must have node \"container\" and be the target root element {rootName}.";
        }
        if (targetRoot is not null && !string.Equals(RulePaths.LocalName(rules[0].Target), RulePaths.LocalName(targetRoot), StringComparison.Ordinal))
        {
            return $"The top-level rule's target is '{rules[0].Target}' but the target root element is {rootName}.";
        }
        return null;
    }

    /// <summary>The text between the first '{' and the last '}', after removing any code fence.</summary>
    internal static string? ExtractJson(string reply)
    {
        var start = reply.IndexOf('{');
        var end = reply.LastIndexOf('}');
        return start >= 0 && end > start ? reply[start..(end + 1)] : null;
    }

    private static void Normalize(JsonObject root)
    {
        if (root["rules"] is JsonArray rules)
        {
            NormalizeRules(rules);
        }
    }

    private static void NormalizeRules(JsonArray rules)
    {
        foreach (var item in rules)
        {
            if (item is not JsonObject rule)
            {
                continue;
            }
            rule["id"] = "pending";
            rule["status"] = "suggested";
            rule["origin"] = "ai";
            if (rule["confidence"] is JsonValue confidence && confidence.TryGetValue<double>(out var number))
            {
                rule["confidence"] = Math.Clamp(number, 0, 1);
            }
            if (rule["children"] is JsonArray children)
            {
                NormalizeRules(children);
            }
        }
    }
}
