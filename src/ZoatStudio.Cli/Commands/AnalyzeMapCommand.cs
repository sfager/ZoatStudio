using Microsoft.Extensions.AI;
using ZoatStudio.AI;
using ZoatStudio.AI.Providers;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Mapping;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Cli.Commands;

/// <summary>zoatstudio analyze --map &lt;project&gt; &lt;mapping&gt; asks the AI for suggested rules and writes them into the mapping file.</summary>
internal static class AnalyzeMapCommand
{
    /// <summary>Creates the chat client for a profile. Tests replace it with a fake.</summary>
    internal delegate IChatClient? ClientFactory(AiProviderProfile profile, out string? problem);

    internal static async Task<int> RunAsync(
        string path, string mappingName, IReadOnlyList<string> hints, string? profileName,
        TextWriter output, TextWriter error, CancellationToken cancellationToken,
        ClientFactory? clientFactory = null, string? settingsPath = null)
    {
        var (store, project, exit) = await CliProject.OpenAsync(path, error, cancellationToken);
        if (project is null)
        {
            return exit;
        }

        var mapping = project.Mappings.FirstOrDefault(m => m.Definition.Id == mappingName || m.RelativePath == mappingName);
        if (mapping is null)
        {
            error.WriteLine($"error: no mapping '{mappingName}' in the project. Available: {string.Join(", ", project.Mappings.Select(m => m.Definition.Id))}.");
            return 1;
        }

        var (settings, settingsProblem) = AiAppSettings.Load(settingsPath ?? AiAppSettings.DefaultPath());
        if (settingsProblem is not null)
        {
            error.WriteLine("warning: " + settingsProblem + " Using the default settings.");
        }
        var profile = settings.Resolve(profileName ?? project.Manifest.Ai.Profile);
        if (profile is null)
        {
            error.WriteLine($"error ZS5003: the AI profile '{profileName ?? project.Manifest.Ai.Profile}' is not defined in settings.json.");
            return 1;
        }

        using var client = (clientFactory ?? ChatClientFactory.Create).Invoke(profile, out var clientProblem);
        if (client is null)
        {
            error.WriteLine("error: " + clientProblem);
            return 1;
        }

        var schemaValidator = Services.CreateSchemaValidator(error);
        if (schemaValidator is null)
        {
            return 2;
        }

        var definition = mapping.Definition;
        var diagnostics = new List<Diagnostic>();
        var source = ProjectPipeline.AnalyzeDocument(project, definition.Source, "source", diagnostics);
        var target = ProjectPipeline.AnalyzeDocument(project, definition.Target, "target", diagnostics);
        foreach (var diagnostic in diagnostics)
        {
            error.WriteLine(DiagnosticFormat.Format(diagnostic));
        }
        if (source is null || target is null)
        {
            return 1;
        }

        var log = new FolderAiRunLog(Path.Combine(project.Folder, ".zoatstudio", "ai-log"));
        var analyzer = new MappingAnalyzer(client, schemaValidator, new MappingValidator(), log, profile.UsesSchema);
        output.WriteLine($"Asking {profile.Provider} ({profile.Model}) to analyze '{definition.Id}'...");
        var analysis = await analyzer.AnalyzeAsync(
            source, target, new MappingAnalysisOptions(definition, hints, project.Manifest.Ai.ShareSampleValues, new CallbackProgress<AnalysisProgress>(p =>
            {
                if (p.Parts > 1)
                {
                    output.WriteLine($"  part {p.Part} of {p.Parts}: {p.Description}");
                }
            })), cancellationToken);

        foreach (var diagnostic in analysis.Diagnostics)
        {
            error.WriteLine(DiagnosticFormat.Format(diagnostic));
        }
        if (analysis.Definition is null)
        {
            error.WriteLine("No rules were written.");
            return 1;
        }

        var updated = project with { Mappings = [.. project.Mappings.Select(m => m == mapping ? m with { Definition = analysis.Definition } : m)] };
        await store.SaveAsync(updated, cancellationToken);
        Report(definition, analysis, settings.ConfidenceThreshold, mapping.RelativePath, output);
        return analysis.Diagnostics.Any(d => d.Severity == Severity.Error) ? 1 : 0;
    }

    private static void Report(MappingDefinition before, MappingAnalysis analysis, double threshold, string file, TextWriter output)
    {
        var suggested = Flatten(analysis.Definition!.Rules).Where(r => r.Rule.Status == RuleStatus.Suggested && r.Rule.Origin == RuleOrigin.Ai).ToList();
        var previous = Flatten(before.Rules).Count(r => r.Rule.Status == RuleStatus.Suggested && r.Rule.Origin == RuleOrigin.Ai);
        output.WriteLine($"Wrote {suggested.Count} suggested rule(s) to {file} (replacing {previous} earlier suggestion(s)). Approved, user and rejected rules are unchanged.");

        var low = suggested.Where(r => r.Rule.Confidence is { } c && c < threshold).ToList();
        if (low.Count > 0)
        {
            output.WriteLine($"Review these first (confidence below {threshold:0.##}):");
            foreach (var (rule, rulePath) in low)
            {
                output.WriteLine($"  {rule.Id}  {rulePath}  {rule.Confidence:0.##}  {rule.Rationale}");
            }
        }
        if (analysis.Questions.Count > 0)
        {
            output.WriteLine("Questions from the model (answer them with --hint and run again):");
            foreach (var question in analysis.Questions)
            {
                output.WriteLine("  - " + question);
            }
        }
    }

    private static IEnumerable<(MappingRule Rule, string Path)> Flatten(IEnumerable<MappingRule> rules, string parent = "")
    {
        foreach (var rule in rules)
        {
            var path = parent + "/" + rule.Target;
            yield return (rule, path);
            foreach (var child in Flatten(rule.Children ?? [], path))
            {
                yield return child;
            }
        }
    }
}
