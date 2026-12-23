using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

/// <summary>
/// Approving and rejecting rules. Pure functions over a definition, like <see cref="MappingEditor"/>. Only the status changes:
/// origin, confidence and rationale stay, so the review history of an AI rule is still visible after it is approved.
/// A rejected rule stays in the file (so the analyzer does not propose it again) and is not generated.
/// </summary>
public static class RuleReview
{
    /// <summary>Sets the status of one rule. Returns the definition unchanged when the rule does not exist.</summary>
    public static EditResult SetStatus(MappingDefinition definition, string ruleId, RuleStatus status)
    {
        var found = false;
        var rules = Rewrite(definition.Rules, rule =>
        {
            if (rule.Id != ruleId)
            {
                return rule;
            }
            found = true;
            return rule with { Status = status };
        });
        return found
            ? new EditResult(definition with { Rules = rules }, ruleId)
            : new EditResult(definition, Problem: new ZoatStudio.Core.Diagnostics.Diagnostic(ZoatStudio.Core.Diagnostics.Severity.Error,
                MappingDiagnosticCodes.UnknownEditTarget, $"There is no rule '{ruleId}' in this mapping."));
    }

    /// <summary>The suggested rules whose confidence is at least <paramref name="threshold"/>. A rule without a confidence never qualifies.</summary>
    public static IReadOnlyList<MappingRule> ApprovableAtLeast(MappingDefinition definition, double threshold) =>
        [.. RuleIds.All(definition.Rules).Where(r => r.Status == RuleStatus.Suggested && r.Confidence is { } c && c >= threshold)];

    /// <summary>Approves every suggested rule with a confidence of at least <paramref name="threshold"/>. Rejected and approved rules are not touched.</summary>
    public static (MappingDefinition Definition, int Approved) ApproveAtLeast(MappingDefinition definition, double threshold)
    {
        var count = 0;
        var rules = Rewrite(definition.Rules, rule =>
        {
            if (rule.Status != RuleStatus.Suggested || rule.Confidence is not { } c || c < threshold)
            {
                return rule;
            }
            count++;
            return rule with { Status = RuleStatus.Approved };
        });
        return count == 0 ? (definition, 0) : (definition with { Rules = rules }, count);
    }

    private static IReadOnlyList<MappingRule> Rewrite(IReadOnlyList<MappingRule> rules, Func<MappingRule, MappingRule> change) =>
        [.. rules.Select(rule =>
        {
            var changed = change(rule);
            return changed.Children is { Count: > 0 } children ? changed with { Children = Rewrite(children, change) } : changed;
        })];
}
