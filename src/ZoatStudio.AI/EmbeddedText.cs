using System.Reflection;

namespace ZoatStudio.AI;

/// <summary>Reads the schema and prompt files embedded in this assembly.</summary>
internal static class EmbeddedText
{
    public static string Read(string name)
    {
        using var stream = typeof(EmbeddedText).Assembly.GetManifestResourceStream(name)
            ?? throw new InvalidOperationException($"The resource '{name}' is not embedded in ZoatStudio.AI.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }
}

/// <summary>The embedded copy of schemas/ai-mapping-proposal.schema.json.</summary>
public static class ProposalSchema
{
    private static readonly Lazy<string> Text = new(() => EmbeddedText.Read("ai-mapping-proposal.schema.json"));

    public static string Json => Text.Value;
}
