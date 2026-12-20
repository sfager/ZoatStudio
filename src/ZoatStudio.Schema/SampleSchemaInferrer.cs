using System.Xml.Linq;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema;

/// <summary>Infers a <see cref="SchemaModel"/> from one or more sample XML documents.</summary>
public sealed class SampleSchemaInferrer
{
    internal const int MaxSampleValues = 5;
    internal const int MaxSampleValueLength = 80;

    private static readonly XNamespace XsiNamespace = "http://www.w3.org/2001/XMLSchema-instance";

    public SchemaResult Infer(IReadOnlyList<SchemaSource> samples, long maxCharacters)
    {
        var diagnostics = new List<Diagnostic>();
        var hints = new Dictionary<string, string>(StringComparer.Ordinal);
        Accumulator? root = null;
        var rootName = default(XName);

        foreach (var sample in samples)
        {
            var (document, problem) = SecureXml.Load(sample.Name, sample.Content, maxCharacters);
            if (problem is not null)
            {
                diagnostics.Add(problem);
                continue;
            }
            var element = document!.Root;
            if (element is null)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, DiagnosticCodes.NoRootElement, $"'{sample.Name}' has no root element.",
                    new DiagnosticLocation(File: sample.Name)));
                continue;
            }
            if (root is null)
            {
                rootName = element.Name;
                root = new Accumulator(element.Name, SchemaNodeKind.Element);
            }
            else if (element.Name != rootName)
            {
                diagnostics.Add(new Diagnostic(Severity.Warning, DiagnosticCodes.RootMismatch,
                    $"'{sample.Name}' has root '{element.Name.LocalName}', but the first sample has root '{rootName!.LocalName}'. The sample was skipped.",
                    new DiagnosticLocation(File: sample.Name)));
                continue;
            }
            root.Instances++;
            root.PresentIn++;
            Visit(element, root, hints);
        }

        if (root is null)
        {
            return new SchemaResult(null, diagnostics);
        }

        var prefixes = new PrefixTable(hints);
        var node = Finish(root, "", 1, 1, prefixes, diagnostics);
        return new SchemaResult(new SchemaModel(node, prefixes.ToDictionary(), SchemaOrigin.Samples), diagnostics);
    }

    private static void Visit(XElement element, Accumulator accumulator, Dictionary<string, string> hints)
    {
        foreach (var attribute in element.Attributes())
        {
            if (attribute.IsNamespaceDeclaration)
            {
                if (attribute.Name.LocalName != "xmlns")
                {
                    hints.TryAdd(attribute.Value, attribute.Name.LocalName);
                }
                continue;
            }
            if (attribute.Name.Namespace == XsiNamespace || attribute.Name.Namespace == XNamespace.Xml)
            {
                continue;
            }
            var child = accumulator.Child(attribute.Name, SchemaNodeKind.Attribute);
            child.Instances++;
            child.PresentIn++;
            child.AddValue(attribute.Value);
            child.MaxPerParent = Math.Max(child.MaxPerParent, 1);
        }

        var elements = element.Elements().ToList();
        if (elements.Count == 0)
        {
            accumulator.AddValue(element.Value);
            return;
        }

        accumulator.HasChildElements = true;
        foreach (var group in elements.GroupBy(e => e.Name))
        {
            var child = accumulator.Child(group.Key, SchemaNodeKind.Element);
            child.PresentIn++;
            child.MaxPerParent = Math.Max(child.MaxPerParent, group.Count());
            foreach (var instance in group)
            {
                child.Instances++;
                Visit(instance, child, hints);
            }
        }
    }

    /// <summary>Counts parent instances so that "missing in some parent" can be told from "always present".</summary>
    private static SchemaNode Finish(Accumulator accumulator, string parentPath, int min, int? max, PrefixTable prefixes, List<Diagnostic> diagnostics)
    {
        var uri = accumulator.Name.NamespaceName;
        var qualified = prefixes.Qualify(uri, accumulator.Name.LocalName);
        var path = accumulator.Kind == SchemaNodeKind.Attribute ? parentPath + "/@" + qualified : parentPath + "/" + qualified;

        string dataType;
        if (accumulator.HasChildElements)
        {
            dataType = "";
        }
        else
        {
            dataType = SampleValueTypes.Combine(accumulator.Types) ?? SampleValueTypes.String;
            if (SampleValueTypes.Combine(accumulator.Types) is null)
            {
                diagnostics.Add(new Diagnostic(Severity.Warning, DiagnosticCodes.InconsistentTypes,
                    $"Values at {path} do not share one type ({string.Join(", ", accumulator.Types.Order(StringComparer.Ordinal))}); xs:string is used.",
                    new DiagnosticLocation(Path: path)));
            }
        }

        var children = new List<SchemaNode>();
        foreach (var attribute in accumulator.Children.Where(c => c.Kind == SchemaNodeKind.Attribute))
        {
            children.Add(Finish(attribute, path, attribute.PresentIn == accumulator.Instances ? 1 : 0, 1, prefixes, diagnostics));
        }
        foreach (var child in accumulator.Children.Where(c => c.Kind == SchemaNodeKind.Element))
        {
            children.Add(Finish(child, path, child.PresentIn == accumulator.Instances ? 1 : 0, child.MaxPerParent > 1 ? null : 1, prefixes, diagnostics));
        }

        return new SchemaNode(accumulator.Name.LocalName, string.IsNullOrEmpty(uri) ? null : uri, path, accumulator.Kind, dataType,
            min, max, IsChoice: false, IsRecursive: false, accumulator.SampleValues, null, null, children);
    }

    private sealed class Accumulator(XName name, SchemaNodeKind kind)
    {
        private readonly List<Accumulator> _children = [];
        private readonly Dictionary<(SchemaNodeKind, XName), Accumulator> _index = [];

        public XName Name { get; } = name;
        public SchemaNodeKind Kind { get; } = kind;
        public int Instances { get; set; }
        public int PresentIn { get; set; }
        public int MaxPerParent { get; set; }
        public bool HasChildElements { get; set; }
        public HashSet<string> Types { get; } = new(StringComparer.Ordinal);
        public List<string> SampleValues { get; } = [];
        public IReadOnlyList<Accumulator> Children => _children;

        public Accumulator Child(XName childName, SchemaNodeKind childKind)
        {
            if (!_index.TryGetValue((childKind, childName), out var child))
            {
                child = new Accumulator(childName, childKind);
                _index[(childKind, childName)] = child;
                _children.Add(child);
            }
            return child;
        }

        public void AddValue(string raw)
        {
            var value = raw.Trim();
            if (value.Length == 0)
            {
                return;
            }
            Types.Add(SampleValueTypes.Infer(value));
            var shown = value.Length > MaxSampleValueLength ? value[..MaxSampleValueLength] : value;
            if (SampleValues.Count < MaxSampleValues && !SampleValues.Contains(shown, StringComparer.Ordinal))
            {
                SampleValues.Add(shown);
            }
        }
    }
}
