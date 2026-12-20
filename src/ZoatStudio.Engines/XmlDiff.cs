using System.Xml.Linq;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Engines;

public sealed record XmlDifference(string Path, string Message);

/// <summary>
/// Compares two XML documents by meaning: whitespace between elements, attribute order, comments and namespace prefixes
/// are ignored. Differences are reported by path.
/// </summary>
public static class XmlDiff
{
    public static IReadOnlyList<XmlDifference> Compare(XDocument expected, XDocument actual)
    {
        var differences = new List<XmlDifference>();
        if (expected.Root is null || actual.Root is null)
        {
            if (expected.Root is null != actual.Root is null)
            {
                differences.Add(new XmlDifference("/", "one document is empty"));
            }
            return differences;
        }
        CompareElements(expected.Root, actual.Root, "", differences);
        return differences;
    }

    public static XDocument Parse(string xml)
    {
        using var reader = SecureXml.CreateReader(xml);
        return XDocument.Load(reader);
    }

    private static void CompareElements(XElement expected, XElement actual, string parentPath, List<XmlDifference> differences)
    {
        var path = parentPath + "/" + Display(expected.Name) + Position(expected);
        if (expected.Name != actual.Name)
        {
            differences.Add(new XmlDifference(path, $"expected element {Display(expected.Name)} but found {Display(actual.Name)}"));
            return;
        }

        CompareAttributes(expected, actual, path, differences);

        var expectedChildren = expected.Elements().ToList();
        var actualChildren = actual.Elements().ToList();
        if (expectedChildren.Count == 0 && actualChildren.Count == 0)
        {
            var expectedText = Normalise(expected.Value);
            var actualText = Normalise(actual.Value);
            if (expectedText != actualText)
            {
                differences.Add(new XmlDifference(path, $"expected text '{expectedText}' but found '{actualText}'"));
            }
            return;
        }

        var count = Math.Min(expectedChildren.Count, actualChildren.Count);
        for (var i = 0; i < count; i++)
        {
            CompareElements(expectedChildren[i], actualChildren[i], path, differences);
        }
        for (var i = count; i < expectedChildren.Count; i++)
        {
            differences.Add(new XmlDifference(path + "/" + Display(expectedChildren[i].Name), "expected element is missing"));
        }
        for (var i = count; i < actualChildren.Count; i++)
        {
            differences.Add(new XmlDifference(path + "/" + Display(actualChildren[i].Name), "unexpected element"));
        }
    }

    private static void CompareAttributes(XElement expected, XElement actual, string path, List<XmlDifference> differences)
    {
        var expectedAttributes = expected.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name, a => a.Value);
        var actualAttributes = actual.Attributes().Where(a => !a.IsNamespaceDeclaration).ToDictionary(a => a.Name, a => a.Value);
        foreach (var (name, value) in expectedAttributes.OrderBy(a => a.Key.ToString(), StringComparer.Ordinal))
        {
            if (!actualAttributes.TryGetValue(name, out var found))
            {
                differences.Add(new XmlDifference($"{path}/@{Display(name)}", "expected attribute is missing"));
            }
            else if (found != value)
            {
                differences.Add(new XmlDifference($"{path}/@{Display(name)}", $"expected '{value}' but found '{found}'"));
            }
        }
        foreach (var name in actualAttributes.Keys.Where(k => !expectedAttributes.ContainsKey(k)).OrderBy(k => k.ToString(), StringComparer.Ordinal))
        {
            differences.Add(new XmlDifference($"{path}/@{Display(name)}", "unexpected attribute"));
        }
    }

    private static string Normalise(string text) => string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Display(XName name) => name.Namespace == XNamespace.None ? name.LocalName : $"{{{name.NamespaceName}}}{name.LocalName}";

    /// <summary>"[n]" when an element has same-named siblings before or after it, so paths point at one element.</summary>
    private static string Position(XElement element)
    {
        var siblings = element.Parent?.Elements(element.Name).ToList();
        return siblings is { Count: > 1 } ? $"[{siblings.IndexOf(element) + 1}]" : "";
    }
}
