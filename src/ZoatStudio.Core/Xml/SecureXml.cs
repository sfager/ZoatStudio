using System.Xml;

namespace ZoatStudio.Core.Xml;

/// <summary>The one place that decides how XML is read: DTDs prohibited, no resolver, bounded size.</summary>
public static class SecureXml
{
    public const long DefaultMaxCharacters = 100_000_000;

    public static XmlReaderSettings CreateSettings(long maxCharacters = DefaultMaxCharacters) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = maxCharacters,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = true,
    };

    public static XmlReader CreateReader(string text, string? baseUri = null, long maxCharacters = DefaultMaxCharacters) =>
        XmlReader.Create(new StringReader(text), CreateSettings(maxCharacters), baseUri);

    public static XmlReader CreateReader(Stream stream, long maxCharacters = DefaultMaxCharacters) =>
        XmlReader.Create(stream, CreateSettings(maxCharacters));
}
