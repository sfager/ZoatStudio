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
    bool useResponseSchema = false) : IXmlMappingAnalyzer
{
    /// <summary>Above this many nodes on either side the outline is large. Splitting per target subtree is not built yet (ADR 0008).</summary>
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

        foreach (var (role, model) in new[] { ("source", source), ("target", target) })
        {
            var count = CountNodes(model.Root);
            if (count > LargeSchemaNodeCount)
            {
                diagnostics.Add(new Diagnostic(Severity.Warning, AiDiagnosticCodes.LargeSchema,
                    $"The {role} schema has {count} nodes (more than {LargeSchemaNodeCount}). It is analyzed in one request, so the model may miss parts of it."));
            }
        }

        var messages = PromptBuilder.BuildAnalysis(source, target, options, sourceNamespaces, targetNamespaces).ToList();
        var chatOptions = new ChatOptions
        {
            ResponseFormat = useResponseSchema
                ? ChatResponseFormat.ForJsonSchema(JsonDocument.Parse(ProposalSchema.Json).RootElement.Clone(), "mapping_proposal", "A draft mapping for Zoat Studio")
                : ChatResponseFormat.Json,
            Temperature = 0,
        };
        var run = new AiRunRecord(PromptBuilder.AnalysisVersion, DateTimeOffset.UtcNow, messages.Select(m => new AiLogMessage(m.Role.Value, m.Text)).ToList());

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
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.ProviderFailed, "The AI provider call failed: " + ex.Message));
                await LogAsync(run, diagnostics, cancellationToken).ConfigureAwait(false);
                return new MappingAnalysis(null, [], diagnostics, PromptBuilder.AnalysisVersion);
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
                "The model's reply could not be used, even after one repair request: " + error));
            await LogAsync(run, diagnostics, cancellationToken).ConfigureAwait(false);
            return new MappingAnalysis(null, [], diagnostics, PromptBuilder.AnalysisVersion);
        }

        var withIds = ProposalProcessor.AssignIds(proposal.Rules);
        var (rules, dropped) = ProposalProcessor.DropInvalid(withIds, definition, source, target, mappingValidator);
        diagnostics.AddRange(dropped);
        if (rules.Count == 0)
        {
            await LogAsync(run, diagnostics, cancellationToken).ConfigureAwait(false);
            return new MappingAnalysis(null, proposal.Questions, diagnostics, PromptBuilder.AnalysisVersion);
        }

        var unmappedSource = KnownPaths(proposal.UnmappedSource, source, definition.Source.Namespaces, "source", diagnostics);
        var unmappedTarget = KnownPaths(proposal.UnmappedTarget, target, definition.Target.Namespaces, "target", diagnostics);
        var merged = MappingMerger.Merge(definition, rules, unmappedSource, unmappedTarget, target);

        await LogAsync(run, diagnostics, cancellationToken).ConfigureAwait(false);
        return new MappingAnalysis(merged, proposal.Questions, diagnostics, PromptBuilder.AnalysisVersion);
    }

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

    private async Task LogAsync(AiRunRecord run, List<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        if (runLog is null)
        {
            return;
        }
        await runLog.WriteAsync(run with { Diagnostics = diagnostics.Select(d => $"{d.Severity} {d.Code}: {d.Message}").ToList() }, cancellationToken)
            .ConfigureAwait(false);
    }
}
