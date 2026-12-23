using System.Text.Json;
using Microsoft.Extensions.AI;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.AI;

/// <summary>
/// Asks a model for a draft mapping and turns the reply into suggested rules. The model never writes XSLT and nothing it
/// returns is trusted: every path, function and expression is checked by the same validator that checks user rules.
/// </summary>
public sealed class MappingAnalyzer(
    IChatClient client,
    IJsonSchemaValidator schemaValidator,
    IMappingValidator mappingValidator,
    IAiRunLog? runLog = null,
    bool useResponseSchema = false,
    int maxRequestNodes = MappingAnalyzer.LargeSchemaNodeCount) : IXmlMappingAnalyzer
{
    /// <summary>
    /// Above this many nodes the target is analyzed in several requests, one per piece of the target (ADR 0013). A source
    /// above it is still sent whole with every request, and ZS5020 warns that the model may miss parts of it.
    /// </summary>
    public const int LargeSchemaNodeCount = 400;

    public async Task<MappingAnalysis> AnalyzeAsync(
        SchemaModel source, SchemaModel target, MappingAnalysisOptions options, CancellationToken cancellationToken)
    {
        var diagnostics = new List<Diagnostic>();
        var definition = options.Definition;
        var sourceNamespaces = EffectiveNamespaces(definition.Source, source);
        var targetNamespaces = EffectiveNamespaces(definition.Target, target);
        definition = definition with
        {
            Source = definition.Source with { Namespaces = sourceNamespaces },
            Target = definition.Target with { Namespaces = targetNamespaces },
        };
        options = options with { Definition = definition };

        var sourceCount = CountNodes(source.Root);
        if (sourceCount > maxRequestNodes)
        {
            diagnostics.Add(new Diagnostic(Severity.Warning, AiDiagnosticCodes.LargeSchema,
                $"The source schema has {sourceCount} nodes (more than {maxRequestNodes}). It is sent whole with every request, so the model may miss parts of it."));
        }

        var pieces = CountNodes(target.Root) > maxRequestNodes ? Partition(target.Root, maxRequestNodes) : [target.Root];
        var split = pieces.Count > 1;
        if (split)
        {
            diagnostics.Add(new Diagnostic(Severity.Info, AiDiagnosticCodes.SplitAnalysis,
                $"The target schema has {CountNodes(target.Root)} nodes (more than {maxRequestNodes}). It is analyzed in {pieces.Count} requests, one for each part of the target."));
        }

        var runs = new List<AiRunRecord>();
        var ruleSets = new List<IReadOnlyList<MappingRule>>();
        var questions = new List<string>();
        var unmappedTarget = new List<string>();
        var unmappedSource = new List<string>();

        for (var i = 0; i < pieces.Count; i++)
        {
            var piece = target with { Root = pieces[i] };
            var label = split ? $"part {i + 1} of {pieces.Count} ({PieceLabel(pieces[i])}): " : "";
            var pieceOptions = split
                ? options with { Hints = [.. options.Hints, $"The target outline shows only part {i + 1} of {pieces.Count} of a larger target schema. Map only what it shows; the other parts are analyzed in separate requests."] }
                : options;

            options.Progress?.Report(new AnalysisProgress(i + 1, pieces.Count, PieceLabel(pieces[i])));
            var outcome = await RequestAsync(source, piece, pieceOptions, definition, split, label, diagnostics, runs, cancellationToken).ConfigureAwait(false);
            if (outcome.Failed)
            {
                await LogAsync(runs, diagnostics, cancellationToken).ConfigureAwait(false);
                return new MappingAnalysis(null, [], diagnostics, PromptBuilder.AnalysisVersion);
            }
            if (outcome.Proposal is null)
            {
                continue;
            }

            foreach (var question in outcome.Proposal.Questions.Where(q => !questions.Contains(q, StringComparer.Ordinal)))
            {
                questions.Add(question);
            }
            if (outcome.Rules.Count > 0)
            {
                ruleSets.Add(outcome.Rules);
                unmappedTarget.AddRange(KnownPaths(outcome.Proposal.UnmappedTarget, target, definition.Target.Namespaces, "target", diagnostics));
                if (!split)
                {
                    unmappedSource.AddRange(KnownPaths(outcome.Proposal.UnmappedSource, source, definition.Source.Namespaces, "source", diagnostics));
                }
            }
        }

        if (ruleSets.Count == 0)
        {
            await LogAsync(runs, diagnostics, cancellationToken).ConfigureAwait(false);
            return new MappingAnalysis(null, questions, diagnostics, PromptBuilder.AnalysisVersion);
        }

        // A piece cannot say which source paths another piece used, so a split run leaves the source side of "unmapped" alone.
        var rules = split ? ProposalProcessor.AssignIds(CombineRules(ruleSets)) : ruleSets[0];
        var merged = MappingMerger.Merge(definition, rules, unmappedSource, unmappedTarget, target);

        await LogAsync(runs, diagnostics, cancellationToken).ConfigureAwait(false);
        return new MappingAnalysis(merged, questions, diagnostics, PromptBuilder.AnalysisVersion);
    }

    private sealed record Outcome(Proposal? Proposal, IReadOnlyList<MappingRule> Rules, bool Failed);

    /// <summary>One request, with one repair attempt. Appends its diagnostics and its log record; a provider failure is final.</summary>
    private async Task<Outcome> RequestAsync(
        SchemaModel source, SchemaModel target, MappingAnalysisOptions options, MappingDefinition definition, bool split, string label,
        List<Diagnostic> diagnostics, List<AiRunRecord> runs, CancellationToken cancellationToken)
    {
        var messages = PromptBuilder.BuildAnalysis(source, target, options, definition.Source.Namespaces, definition.Target.Namespaces).ToList();
        var chatOptions = new ChatOptions
        {
            ResponseFormat = useResponseSchema
                ? ChatResponseFormat.ForJsonSchema(JsonDocument.Parse(ProposalSchema.Json).RootElement.Clone(), "mapping_proposal", "A draft mapping for Zoat Studio")
                : ChatResponseFormat.Json,
            Temperature = 0,
        };
        var run = new AiRunRecord(PromptBuilder.AnalysisVersion, DateTimeOffset.UtcNow, messages.Select(m => new AiLogMessage(m.Role.Value, m.Text)).ToList());
        runs.Add(run);

        Proposal? proposal = null;
        string? error = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            string reply;
            try
            {
                var response = await client.GetResponseAsync(messages, chatOptions, cancellationToken).ConfigureAwait(false);
                reply = response.Text;
            }
            // A timeout surfaces as an OperationCanceledException too; only the caller's own token means "cancelled".
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.ProviderFailed, "The AI provider call failed" + (split ? $" for {label.TrimEnd(' ', ':')}" : "") + ": " + (ex is OperationCanceledException ? "the request timed out." : ex.Message)));
                return new Outcome(null, [], true);
            }

            run.Messages.Add(new AiLogMessage("assistant", reply));
            (proposal, error) = ProposalParser.Parse(reply, schemaValidator, definition.Target.Root);
            if (proposal is not null)
            {
                break;
            }

            if (attempt == 0)
            {
                var repair = $"Your reply could not be used.\n{error}\nReply again with the corrected JSON object only.";
                messages.Add(new ChatMessage(ChatRole.Assistant, reply));
                messages.Add(new ChatMessage(ChatRole.User, repair));
                run.Messages.Add(new AiLogMessage("user", repair));
            }
        }

        if (proposal is null)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.UnusableReply,
                $"The model's reply {(split ? "for " + label.TrimEnd(' ', ':') + " " : "")}could not be used, even after one repair request: " + error));
            return new Outcome(null, [], false);
        }

        var withIds = ProposalProcessor.AssignIds(proposal.Rules);
        var (rules, dropped) = ProposalProcessor.DropInvalid(withIds, definition, source, target, mappingValidator);
        diagnostics.AddRange(dropped);
        return new Outcome(proposal, rules, false);
    }

    /// <summary>
    /// Cuts a target into pieces of at most <paramref name="budget"/> nodes below the piece's top node, in schema order. Every piece
    /// keeps the path down from the root, so its rules and paths mean the same as in the whole schema. A child that is too big
    /// on its own is cut again.
    /// </summary>
    internal static IReadOnlyList<SchemaNode> Partition(SchemaNode node, int budget)
    {
        if (CountNodes(node) - 1 <= budget)
        {
            return [node];
        }

        var pieces = new List<SchemaNode>();
        var batch = new List<SchemaNode>();
        var size = 0;
        void Flush()
        {
            if (batch.Count > 0)
            {
                pieces.Add(node with { Children = batch.ToList() });
                batch.Clear();
                size = 0;
            }
        }

        foreach (var child in node.Children)
        {
            var count = CountNodes(child);
            if (count > budget)
            {
                Flush();
                pieces.AddRange(Partition(child, budget).Select(p => node with { Children = [p] }));
                continue;
            }
            if (size + count > budget)
            {
                Flush();
            }
            batch.Add(child);
            size += count;
        }
        Flush();
        return pieces;
    }

    private static string PieceLabel(SchemaNode piece)
    {
        var names = new List<string>();
        var node = piece;
        while (node.Children.Count == 1 && node.Children[0].Kind == SchemaNodeKind.Element)
        {
            names.Add(node.Name);
            node = node.Children[0];
        }
        names.Add(node.Name);
        var first = node.Children.Count > 0 && node.Children.Count > 1 ? $"/{node.Children[0].Name}…" : "";
        return string.Join('/', names) + first;
    }

    /// <summary>Joins the proposals of the pieces: rules for the same target container become one, with their children in piece order.</summary>
    private static List<MappingRule> CombineRules(IEnumerable<IReadOnlyList<MappingRule>> sets)
    {
        var result = new List<MappingRule>();
        foreach (var rules in sets)
        {
            foreach (var rule in rules)
            {
                var index = result.FindIndex(r => r.Target == rule.Target && IsGroup(r) && IsGroup(rule));
                if (index < 0)
                {
                    result.Add(rule);
                }
                else
                {
                    var current = result[index];
                    result[index] = current with { Children = CombineRules([current.Children ?? [], rule.Children ?? []]) };
                }
            }
        }
        return result;
    }

    private static bool IsGroup(MappingRule rule) => rule.Node is RuleNode.Container or RuleNode.Repeat;

    /// <summary>The definition's own prefixes, plus any prefix the outline showed the model that the definition does not declare yet.</summary>
    private static Dictionary<string, string> EffectiveNamespaces(DocumentSpec spec, SchemaModel model)
    {
        var result = new Dictionary<string, string>(spec.Namespaces, StringComparer.Ordinal);
        foreach (var (prefix, uri) in model.Namespaces)
        {
            result.TryAdd(prefix, uri);
        }
        return result;
    }

    /// <summary>Unmapped paths the model listed, minus any that do not exist (reported as ZS5010 warnings).</summary>
    private static List<string> KnownPaths(
        IReadOnlyList<UnmappedNote> notes, SchemaModel model, IReadOnlyDictionary<string, string> prefixes, string role, List<Diagnostic> diagnostics)
    {
        var resolver = new SchemaPathResolver(model, prefixes);
        var result = new List<string>();
        foreach (var note in notes)
        {
            if (resolver.Resolve(SchemaPathResolver.Document, note.Path).Resolution == PathResolution.Found)
            {
                result.Add(note.Path);
            }
            else
            {
                diagnostics.Add(new Diagnostic(Severity.Warning, AiDiagnosticCodes.PathNotFound,
                    $"Ignored the unmapped {role} path '{note.Path}': it does not exist.", new DiagnosticLocation(Path: note.Path)));
            }
        }
        return result;
    }

    private static int CountNodes(SchemaNode node) => 1 + node.Children.Sum(CountNodes);

    private async Task LogAsync(List<AiRunRecord> runs, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (runLog is null)
        {
            return;
        }
        var lines = diagnostics.Select(d => $"{d.Severity} {d.Code}: {d.Message}").ToList();
        foreach (var run in runs)
        {
            await runLog.WriteAsync(run with { Diagnostics = lines }, cancellationToken).ConfigureAwait(false);
        }
    }
}
