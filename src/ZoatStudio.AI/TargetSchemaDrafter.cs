using System.Xml;
using Microsoft.Extensions.AI;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;
using ZoatStudio.Core.Xml;
using ZoatStudio.Schema;

namespace ZoatStudio.AI;

/// <summary>
/// Turns a plain-language description into a draft target sample. The reply is untrusted input: it is read with the secure XML
/// settings (DTDs refused), checked to be a single well-formed document, then analyzed like any other sample.
/// </summary>
public sealed class TargetSchemaDrafter(IChatClient client, IAiRunLog? runLog = null) : ITargetSchemaDrafter
{
    public const string Version = "target-draft.v1";

    public async Task<SchemaDraft> DraftAsync(string description, SchemaModel? source, CancellationToken cancellationToken)
    {
        var diagnostics = new List<Diagnostic>();
        var messages = BuildMessages(description, source);
        var run = new AiRunRecord(Version, DateTimeOffset.UtcNow, messages.Select(m => new AiLogMessage(m.Role.Value, m.Text)).ToList());

        string? xml = null;
        string? error = null;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            string reply;
            try
            {
                reply = (await client.GetResponseAsync(messages, new ChatOptions { Temperature = 0 }, cancellationToken).ConfigureAwait(false)).Text;
            }
            // A timeout surfaces as an OperationCanceledException too; only the caller's own token means "cancelled".
            catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.ProviderFailed, "The AI provider call failed: " + (ex is OperationCanceledException ? "the request timed out." : ex.Message)));
                return await FinishAsync(run, diagnostics, null, null, cancellationToken).ConfigureAwait(false);
            }

            run.Messages.Add(new AiLogMessage("assistant", reply));
            (xml, error) = CheckXml(reply);
            if (xml is not null)
            {
                break;
            }
            if (attempt == 0)
            {
                var repair = $"Your reply could not be used.\n{error}\nReply again with the XML document only.";
                messages.Add(new ChatMessage(ChatRole.Assistant, reply));
                messages.Add(new ChatMessage(ChatRole.User, repair));
                run.Messages.Add(new AiLogMessage("user", repair));
            }
        }

        if (xml is null)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, AiDiagnosticCodes.UnusableDraft,
                "The model's draft could not be used, even after one repair request: " + error));
            return await FinishAsync(run, diagnostics, null, null, cancellationToken).ConfigureAwait(false);
        }

        var analysis = new SchemaAnalyzer().Analyze(new SchemaInput([], [new SchemaSource("draft.xml", xml)], null));
        diagnostics.AddRange(analysis.Diagnostics);
        var model = analysis.Model is null || analysis.HasErrors ? null : analysis.Model with { Origin = SchemaOrigin.AiDraft };
        return await FinishAsync(run, diagnostics, model is null ? null : xml, model, cancellationToken).ConfigureAwait(false);
    }

    private static List<ChatMessage> BuildMessages(string description, SchemaModel? source)
    {
        var template = EmbeddedText.Read("Prompts/target-draft.v1.md");
        var split = template.IndexOf("\n# User\n", StringComparison.Ordinal);
        var system = template[..split].Replace("# System\n", "", StringComparison.Ordinal).Trim();
        var user = template[(split + "\n# User\n".Length)..].Trim()
            .Replace("{{description}}", description.Trim(), StringComparison.Ordinal)
            .Replace("{{sourceOutline}}", source is null ? "(none)" : SchemaOutlineWriter.Write(source, includeSampleValues: false).TrimEnd(), StringComparison.Ordinal);
        return [new ChatMessage(ChatRole.System, system), new ChatMessage(ChatRole.User, user)];
    }

    /// <summary>Finds the XML in a reply (inside a fence, or after some prose) and checks it with the secure reader.</summary>
    private static (string? Xml, string? Error) CheckXml(string reply)
    {
        var text = reply;
        var fence = text.IndexOf("```", StringComparison.Ordinal);
        if (fence >= 0)
        {
            var bodyStart = text.IndexOf('\n', fence);
            var close = bodyStart < 0 ? -1 : text.IndexOf("```", bodyStart, StringComparison.Ordinal);
            if (bodyStart >= 0 && close > bodyStart)
            {
                text = text[(bodyStart + 1)..close];
            }
        }
        var start = text.IndexOf('<');
        var end = text.LastIndexOf('>');
        if (start < 0 || end < start)
        {
            return (null, "The reply contains no XML document.");
        }
        var xml = text[start..(end + 1)].Trim();

        try
        {
            using var reader = SecureXml.CreateReader(xml);
            var elements = 0;
            while (reader.Read())
            {
                if (reader.NodeType == XmlNodeType.Element && reader.Depth == 0)
                {
                    elements++;
                }
            }
            return elements == 1 ? (xml, null) : (null, "The document must have exactly one root element.");
        }
        catch (XmlException ex)
        {
            return (null, ex.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase)
                ? "The document contains a DOCTYPE, which is not allowed."
                : "The reply is not well-formed XML: " + ex.Message);
        }
    }

    private async Task<SchemaDraft> FinishAsync(AiRunRecord run, List<Diagnostic> diagnostics, string? xml, SchemaModel? model, CancellationToken cancellationToken)
    {
        if (runLog is not null)
        {
            await runLog.WriteAsync(run with { Diagnostics = diagnostics.Select(d => $"{d.Severity} {d.Code}: {d.Message}").ToList() }, cancellationToken)
                .ConfigureAwait(false);
        }
        return new SchemaDraft(xml, model, diagnostics, Version);
    }
}
