using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.AI;

/// <summary>Gives proposed rules their ids, then drops every rule the validator cannot accept, reporting why.</summary>
internal static class ProposalProcessor
{
    private const int MaxPasses = 10;

    public static IReadOnlyList<MappingRule> AssignIds(IReadOnlyList<MappingRule> rules)
    {
        var used = new HashSet<string>(StringComparer.Ordinal);
        return Assign(rules, "", used);
    }

    private static List<MappingRule> Assign(IReadOnlyList<MappingRule> rules, string parent, HashSet<string> used)
    {
        var result = new List<MappingRule>();
        foreach (var rule in rules)
        {
            var path = parent + "/" + rule.Target;
            var id = RulePaths.Slug(path);
            for (var n = 2; !used.Add(id); n++)
            {
                id = RulePaths.Slug(path) + "-" + n;
            }
            result.Add(rule with { Id = id, Children = rule.Children is null ? null : Assign(rule.Children, path, used) });
        }
        return result;
    }

    /// <summary>
    /// Validates the proposal as a definition of its own. A rule with an error is dropped with its children and reported
    /// (ZS5010 path, ZS5011 function, ZS5012 expression, ZS5013 anything else). Returns null rules when no usable root remains.
    /// </summary>
    public static (IReadOnlyList<MappingRule> Rules, List<Diagnostic> Diagnostics) DropInvalid(
        IReadOnlyList<MappingRule> proposed, MappingDefinition candidate, SchemaModel source, SchemaModel target, IMappingValidator validator)
    {
        var diagnostics = new List<Diagnostic>();
        var rules = proposed;

        for (var pass = 0; pass < MaxPasses; pass++)
        {
            var errors = validator.Validate(candidate with { Rules = rules, Overrides = [] }, source, target)
                .Where(d => d.Severity == Severity.Error).ToList();
            if (errors.Count == 0)
            {
                return (rules, diagnostics);
            }

            var paths = RulePaths.Walk(rules).ToDictionary(r => r.Rule.Id, r => r.Path, StringComparer.Ordinal);
            var dropIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var error in errors)
            {
                if (error.Location?.RuleId is { } id && paths.ContainsKey(id))
                {
                    if (dropIds.Add(id))
                    {
                        diagnostics.Add(new Diagnostic(Severity.Warning, Classify(error.Code),
                            $"Dropped suggested rule for {paths[id]}: {error.Message}", new DiagnosticLocation(RuleId: id, Path: paths[id])));
                    }
                }
                else
                {
                    diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.RuleDropped,
                        $"The proposal has no usable rules: {error.Message}"));
                    return ([], diagnostics);
                }
            }
            rules = Remove(rules, dropIds);
        }

        diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.RuleDropped, "The proposal still failed validation after dropping rules."));
        return ([], diagnostics);
    }

    private static List<MappingRule> Remove(IReadOnlyList<MappingRule> rules, HashSet<string> dropIds) =>
        rules.Where(r => !dropIds.Contains(r.Id))
             .Select(r => r.Children is null ? r : r with { Children = Remove(r.Children, dropIds) })
             .ToList();

    private static string Classify(string validatorCode) => validatorCode switch
    {
        "ZS2024" or "ZS2025" => AiDiagnosticCodes.PathNotFound,
        "ZS2021" => AiDiagnosticCodes.UnknownFunction,
        "ZS2030" or "ZS2020" => AiDiagnosticCodes.BadExpression,
        _ => AiDiagnosticCodes.RuleDropped,
    };
}
