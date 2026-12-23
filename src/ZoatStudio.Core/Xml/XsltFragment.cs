using System.Xml;
using System.Xml.Linq;

namespace ZoatStudio.Core.Xml;

/// <summary>Reads hand-written XSLT override fragments safely, with the xsl prefix and the definition's prefixes predeclared.</summary>
public static class XsltFragment
{
    public const string XslNamespace = "http://www.w3.org/1999/XSL/Transform";

    public static XmlReader CreateReader(string fragment, IEnumerable<KeyValuePair<string, string>> namespaces)
    {
        var manager = new XmlNamespaceManager(new NameTable());
        manager.AddNamespace("xsl", XslNamespace);
        foreach (var (prefix, uri) in namespaces)
        {
            if (prefix.Length > 0 && prefix != "xsl")
            {
                manager.AddNamespace(prefix, uri);
            }
        }
        var settings = SecureXml.CreateSettings();
        settings.ConformanceLevel = ConformanceLevel.Fragment;
        settings.IgnoreComments = false;     // a copied template keeps its trace comments, as the generator wrote them
        settings.IgnoreWhitespace = false;   // the space in <xsl:text> </xsl:text> counts; Normalize drops the layout whitespace instead
        return XmlReader.Create(new StringReader(fragment), settings, new XmlParserContext(manager.NameTable, manager, null, XmlSpace.Default));
    }

    /// <summary>
    /// Drops whitespace-only text that is only layout (indentation between elements), as an XSLT processor does when it reads a
    /// stylesheet. The text of xsl:text and anything under xml:space="preserve" is kept.
    /// </summary>
    private static XElement Normalize(XElement element)
    {
        var xmlSpace = XNamespace.Xml + "space";
        var xslText = XName.Get("text", XslNamespace);
        foreach (var text in element.DescendantNodes().OfType<XText>().Where(t => string.IsNullOrWhiteSpace(t.Value)).ToList())
        {
            var parent = text.Parent;
            var keep = parent is not null && (parent.Name == xslText || parent.AncestorsAndSelf().Select(a => (string?)a.Attribute(xmlSpace)).FirstOrDefault(v => v is not null) == "preserve");
            if (!keep)
            {
                text.Remove();
            }
        }
        return element;
    }

    /// <summary>Returns the single xsl:template element, or an explanation of why the fragment has the wrong shape.</summary>
    public static (XElement? Template, string? Problem) ParseTemplate(string fragment, string ruleId, IEnumerable<KeyValuePair<string, string>> namespaces)
    {
        try
        {
            using var reader = CreateReader(fragment, namespaces);
            var nodes = new List<XNode>();
            while (!reader.EOF)
            {
                if (reader.MoveToContent() == XmlNodeType.None)
                {
                    break;
                }
                nodes.Add(XNode.ReadFrom(reader));
            }
            if (nodes.Count != 1 || nodes[0] is not XElement element)
            {
                return (null, "an override must be exactly one xsl:template element");
            }
            if (element.Name != XName.Get("template", XslNamespace))
            {
                return (null, $"the override's root element must be xsl:template, not '{element.Name.LocalName}'");
            }
            if ((string?)element.Attribute("mode") != ruleId)
            {
                return (null, $"the override's mode must be \"{ruleId}\" (the rule id)");
            }
            return (Normalize(element), null);
        }
        catch (XmlException ex)
        {
            return (null, "the override is not well-formed XML: " + ex.Message);
        }
    }
}
