using System.Text;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema;

/// <summary>
/// Renders a compact outline, one line per node, for people and for the AI. Output uses "\n" line endings only.
/// A container is merged with its only child ("Orders/Order") when it is an element with one element child, no attributes,
/// at most one occurrence, and is not a choice member, recursive, or carrying sample values or facets.
/// </summary>
public static class SchemaOutlineWriter
{
    private const int MaxShownValues = 3;

    private static readonly HashSet<string> BareTypes = new(StringComparer.Ordinal)
    {
        "xs:int", "xs:integer", "xs:long", "xs:short", "xs:byte", "xs:decimal", "xs:double", "xs:float",
        "xs:boolean", "xs:unsignedInt", "xs:unsignedLong", "xs:unsignedShort", "xs:unsignedByte",
        "xs:nonNegativeInteger", "xs:positiveInteger", "xs:negativeInteger", "xs:nonPositiveInteger",
    };

    public static string Write(SchemaModel model, bool includeSampleValues = true)
    {
        var prefixes = model.Namespaces.ToDictionary(p => p.Value, p => p.Key, StringComparer.Ordinal);
        var lines = new List<Line>();
        Collect(model.Root, 0, isRoot: true, prefixes, includeSampleValues, lines);

        var labelWidth = lines.Max(l => l.Label.Length) + 2;
        var typeWidth = lines.Max(l => l.Type.Length) + 2;

        var builder = new StringBuilder();
        foreach (var pair in model.Namespaces)
        {
            builder.Append("xmlns:").Append(pair.Key).Append("=\"").Append(pair.Value).Append("\"\n");
        }
        if (model.Namespaces.Count > 0)
        {
            builder.Append('\n');
        }
        foreach (var line in lines)
        {
            var text = line.Label.PadRight(labelWidth) + line.Type.PadRight(typeWidth) + line.Cardinality;
            if (line.Notes.Length > 0)
            {
                text += "  " + line.Notes;
            }
            builder.Append(text.TrimEnd()).Append('\n');
        }
        return builder.ToString();
    }

    private static void Collect(SchemaNode node, int depth, bool isRoot, Dictionary<string, string> prefixes, bool includeSamples, List<Line> lines)
    {
        var current = node;
        var name = Name(node, prefixes);
        var min = node.MinOccurs;
        while (!isRoot && CanCollapse(current))
        {
            var child = current.Children[0];
            name += "/" + Name(child, prefixes);
            min = (int)Math.Min((long)min * child.MinOccurs, int.MaxValue);
            current = child;
        }

        var label = new string(' ', depth * 2) + (isRoot ? "/" : "") + name;
        var notes = new List<string>();
        if (current.MaxOccurs is null or > 1)
        {
            notes.Add("repeating");
        }
        if (current.IsChoice)
        {
            notes.Add("choice");
        }
        if (current.IsRecursive)
        {
            notes.Add("recursive");
        }
        if (current.Facets is { Enumeration.Count: > 0 } facets)
        {
            notes.Add("one of: " + string.Join("|", facets.Enumeration));
        }
        if (includeSamples && current.SampleValues.Count > 0)
        {
            var quote = !BareTypes.Contains(current.DataType);
            notes.Add("e.g. " + string.Join(", ", current.SampleValues.Take(MaxShownValues).Select(v => Format(v, quote))));
        }

        lines.Add(new Line(label, current.DataType, $"[{min}..{(current.MaxOccurs is { } max ? max.ToString() : "*")}]", string.Join("  ", notes)));
        foreach (var child in current.Children)
        {
            Collect(child, depth + 1, isRoot: false, prefixes, includeSamples, lines);
        }
    }

    private static bool CanCollapse(SchemaNode node) =>
        node is { Kind: SchemaNodeKind.Element, IsChoice: false, IsRecursive: false, Facets: null, Children.Count: 1 }
        && node.MaxOccurs is <= 1
        && node.SampleValues.Count == 0
        && node.Children[0].Kind == SchemaNodeKind.Element;

    private static string Name(SchemaNode node, Dictionary<string, string> prefixes)
    {
        var local = node.Kind == SchemaNodeKind.Attribute ? "@" + node.Name : node.Name;
        return node.NamespaceUri is { } uri && prefixes.TryGetValue(uri, out var prefix)
            ? (node.Kind == SchemaNodeKind.Attribute ? "@" + prefix + ":" + node.Name : prefix + ":" + node.Name)
            : local;
    }

    private static string Format(string value, bool quote)
    {
        var flat = value.ReplaceLineEndings(" ");
        return quote ? "\"" + flat.Replace("\"", "\\\"") + "\"" : flat;
    }

    private sealed record Line(string Label, string Type, string Cardinality, string Notes);
}
