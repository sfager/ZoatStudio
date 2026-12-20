using System.Xml;
using System.Xml.Linq;
using ZoatStudio.Core.Diagnostics;

namespace ZoatStudio.Schema;

/// <summary>Every XML document is read through here: DTDs prohibited, no resolver, bounded size.</summary>
internal static class SecureXml
{
    public static XmlReaderSettings CreateSettings(long maxCharacters) => new()
    {
        DtdProcessing = DtdProcessing.Prohibit,
        XmlResolver = null,
        MaxCharactersInDocument = maxCharacters,
        IgnoreComments = true,
        IgnoreProcessingInstructions = true,
        CloseInput = true,
    };

    public static XmlReader CreateReader(string text, string? baseUri, long maxCharacters) =>
        XmlReader.Create(new StringReader(text), CreateSettings(maxCharacters), baseUri);

    /// <summary>Loads a document, returning a diagnostic instead of throwing.</summary>
    public static (XDocument? Document, Diagnostic? Problem) Load(string name, string text, long maxCharacters)
    {
        try
        {
            using var reader = CreateReader(text, null, maxCharacters);
            return (XDocument.Load(reader, LoadOptions.SetLineInfo), null);
        }
        catch (XmlException ex)
        {
            return (null, Classify(name, text, ex));
        }
    }

    /// <summary>Turns a reader failure into ZS1002 (a DTD was present) or ZS1001 (anything else).</summary>
    public static Diagnostic Classify(string name, string text, XmlException ex)
    {
        var location = new DiagnosticLocation(File: name, Line: ex.LineNumber > 0 ? ex.LineNumber : null,
            Column: ex.LinePosition > 0 ? ex.LinePosition : null);
        return ContainsDtd(text)
            ? new Diagnostic(Severity.Error, DiagnosticCodes.DtdNotAllowed,
                $"'{name}' contains a DOCTYPE declaration. DTDs are not allowed, for security reasons.", location)
            : new Diagnostic(Severity.Error, DiagnosticCodes.NotReadable, $"'{name}' is not readable XML: {ex.Message}", location);
    }

    /// <summary>Looks through the prolog (declaration, comments, processing instructions) for a DOCTYPE, without parsing it.</summary>
    private static bool ContainsDtd(string text)
    {
        var position = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
        while (position < text.Length)
        {
            while (position < text.Length && char.IsWhiteSpace(text[position]))
            {
                position++;
            }
            var rest = text.AsSpan(position);
            if (rest.StartsWith("<?", StringComparison.Ordinal))
            {
                var end = rest.IndexOf("?>", StringComparison.Ordinal);
                position = end < 0 ? text.Length : position + end + 2;
            }
            else if (rest.StartsWith("<!--", StringComparison.Ordinal))
            {
                var end = rest.IndexOf("-->", StringComparison.Ordinal);
                position = end < 0 ? text.Length : position + end + 3;
            }
            else
            {
                return rest.StartsWith("<!DOCTYPE", StringComparison.Ordinal);
            }
        }
        return false;
    }
}
