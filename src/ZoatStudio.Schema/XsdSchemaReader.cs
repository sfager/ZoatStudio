using System.Xml;
using System.Xml.Schema;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema;

/// <summary>Compiles XSD files and walks the compiled schema object model into a <see cref="SchemaModel"/>.</summary>
public sealed class XsdSchemaReader
{
    private const string XsdNamespace = "http://www.w3.org/2001/XMLSchema";

    public SchemaResult Read(IReadOnlyList<SchemaSource> files, string? rootElement, long maxCharacters)
    {
        var diagnostics = new List<Diagnostic>();
        var set = new XmlSchemaSet { XmlResolver = null };
        var hints = new Dictionary<string, string>(StringComparer.Ordinal);
        var currentFile = "";

        set.ValidationEventHandler += (_, e) =>
        {
            var isError = e.Severity == XmlSeverityType.Error;
            var ex = e.Exception;
            diagnostics.Add(new Diagnostic(
                isError ? Severity.Error : Severity.Warning,
                isError ? DiagnosticCodes.XsdError : DiagnosticCodes.XsdWarning,
                e.Message,
                new DiagnosticLocation(File: FileName(ex?.SourceUri) ?? currentFile,
                    Line: ex is { LineNumber: > 0 } ? ex.LineNumber : null,
                    Column: ex is { LinePosition: > 0 } ? ex.LinePosition : null)));
        };

        foreach (var file in files)
        {
            currentFile = file.Name;
            set.XmlResolver = file.BaseDirectory is null ? null : new FolderRestrictedResolver(file.BaseDirectory);
            try
            {
                var baseUri = file.BaseDirectory is null ? null : new Uri(Path.Combine(Path.GetFullPath(file.BaseDirectory), file.Name)).AbsoluteUri;
                using var reader = SecureXml.CreateReader(file.Content, baseUri, maxCharacters);
                var schema = set.Add(null, reader);
                if (schema is not null)
                {
                    foreach (var ns in schema.Namespaces.ToArray())
                    {
                        if (ns.Name.Length > 0 && ns.Namespace.Length > 0 && !hints.ContainsKey(ns.Namespace))
                        {
                            hints[ns.Namespace] = ns.Name;
                        }
                    }
                }
            }
            catch (XmlException ex)
            {
                diagnostics.Add(SecureXml.Classify(file.Name, file.Content, ex));
            }
            catch (XmlSchemaException ex)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, DiagnosticCodes.XsdError, ex.Message,
                    new DiagnosticLocation(File: file.Name, Line: ex.LineNumber, Column: ex.LinePosition)));
            }
        }

        if (diagnostics.Any(d => d.Severity == Severity.Error))
        {
            return new SchemaResult(null, diagnostics);
        }

        try
        {
            set.Compile();
        }
        catch (XmlSchemaException ex)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, DiagnosticCodes.XsdError, ex.Message,
                new DiagnosticLocation(File: FileName(ex.SourceUri), Line: ex.LineNumber, Column: ex.LinePosition)));
        }
        if (diagnostics.Any(d => d.Severity == Severity.Error))
        {
            return new SchemaResult(null, diagnostics);
        }

        var root = ChooseRoot(set, rootElement, diagnostics);
        if (root is null)
        {
            return new SchemaResult(null, diagnostics);
        }

        var builder = new Builder(set, new PrefixTable(hints));
        var rootNode = builder.BuildElement(root, "", 1m, 1m, false, []);
        return new SchemaResult(new SchemaModel(rootNode, builder.Prefixes.ToDictionary(), SchemaOrigin.Xsd), diagnostics);
    }

    private static string? FileName(string? uri)
    {
        if (string.IsNullOrEmpty(uri))
        {
            return null;
        }
        return Uri.TryCreate(uri, UriKind.Absolute, out var parsed) && parsed.IsFile ? Path.GetFileName(parsed.LocalPath) : uri;
    }

    private static XmlSchemaElement? ChooseRoot(XmlSchemaSet set, string? requested, List<Diagnostic> diagnostics)
    {
        var globals = set.GlobalElements.Values.Cast<XmlSchemaElement>()
            .OrderBy(e => e.SourceUri, StringComparer.Ordinal).ThenBy(e => e.LineNumber).ThenBy(e => e.LinePosition)
            .ToList();
        if (globals.Count == 0)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, DiagnosticCodes.NoRootElement, "The schema declares no global element, so there is no root element."));
            return null;
        }

        if (requested is not null)
        {
            var match = globals.FirstOrDefault(e => e.QualifiedName.Name == requested || e.QualifiedName.ToString() == requested);
            if (match is null)
            {
                diagnostics.Add(new Diagnostic(Severity.Error, DiagnosticCodes.NoRootElement,
                    $"The schema has no global element named '{requested}'. Available: {string.Join(", ", globals.Select(g => g.QualifiedName.Name))}."));
            }
            return match;
        }

        var referenced = new HashSet<XmlQualifiedName>();
        var visited = new HashSet<XmlSchemaObject>(ReferenceEqualityComparer.Instance);
        foreach (var global in globals)
        {
            CollectReferences(global, global.QualifiedName, referenced, visited);
        }
        var candidates = globals.Where(g => !referenced.Contains(g.QualifiedName)).ToList();
        if (candidates.Count == 0)
        {
            candidates = globals;
        }
        if (candidates.Count > 1)
        {
            diagnostics.Add(new Diagnostic(Severity.Info, DiagnosticCodes.AmbiguousRoot,
                $"{candidates.Count} candidate root elements ({string.Join(", ", candidates.Select(c => c.QualifiedName.Name))}); using '{candidates[0].QualifiedName.Name}'. Name the root to choose another."));
        }
        return candidates[0];
    }

    /// <summary>Finds every element reachable from <paramref name="owner"/> so that top-level elements used by others are not offered as roots.</summary>
    private static void CollectReferences(XmlSchemaElement owner, XmlQualifiedName ownerName, HashSet<XmlQualifiedName> referenced, HashSet<XmlSchemaObject> visited)
    {
        if (owner.ElementSchemaType is not XmlSchemaComplexType complex || !visited.Add(complex))
        {
            return;
        }
        WalkParticle(complex.ContentTypeParticle, ownerName, referenced, visited);
    }

    private static void WalkParticle(XmlSchemaParticle? particle, XmlQualifiedName ownerName, HashSet<XmlQualifiedName> referenced, HashSet<XmlSchemaObject> visited)
    {
        switch (particle)
        {
            case XmlSchemaGroupBase group:
                foreach (XmlSchemaParticle item in group.Items)
                {
                    WalkParticle(item, ownerName, referenced, visited);
                }
                break;
            case XmlSchemaGroupRef groupRef:
                WalkParticle(groupRef.Particle, ownerName, referenced, visited);
                break;
            case XmlSchemaElement element:
                if (!element.RefName.IsEmpty)
                {
                    referenced.Add(element.QualifiedName);
                }
                CollectReferences(element, ownerName, referenced, visited);
                break;
        }
    }

    private sealed class Builder(XmlSchemaSet set, PrefixTable prefixes)
    {
        public PrefixTable Prefixes { get; } = prefixes;

        public SchemaNode BuildElement(XmlSchemaElement element, string parentPath, decimal parentMin, decimal parentMax,
            bool isChoice, IReadOnlyList<XmlSchemaType> branch)
        {
            var name = element.QualifiedName;
            var path = parentPath + "/" + Prefixes.Qualify(name.Namespace, name.Name);
            var type = element.ElementSchemaType;
            var (min, max) = Occurs(element, parentMin, parentMax);
            var documentation = Documentation(element) ?? Documentation(GlobalFor(element));

            if (type is null || type.QualifiedName == new XmlQualifiedName("anyType", XsdNamespace))
            {
                return Node(name, path, SchemaNodeKind.Element, "xs:anyType", min, max, isChoice, false, null, documentation, []);
            }

            var recursive = type is XmlSchemaComplexType && branch.Any(t => ReferenceEquals(t, type));
            if (type is XmlSchemaSimpleType)
            {
                return Node(name, path, SchemaNodeKind.Element, BuiltinName(type), min, max, isChoice, false, FacetsOf(type), documentation, []);
            }

            var complex = (XmlSchemaComplexType)type;
            var hasSimpleContent = complex.ContentType == XmlSchemaContentType.TextOnly;
            var children = new List<SchemaNode>();
            if (!recursive)
            {
                var nextBranch = branch.Append(type).ToList();
                children.AddRange(Attributes(complex, path));
                WalkContent(complex.ContentTypeParticle, path, 1m, 1m, false, nextBranch, children);
            }
            return Node(name, path, SchemaNodeKind.Element, hasSimpleContent ? BuiltinName(complex) : "",
                min, max, isChoice, recursive, hasSimpleContent ? FacetsOf(complex.BaseXmlSchemaType) : null, documentation, children);
        }

        private IEnumerable<SchemaNode> Attributes(XmlSchemaComplexType complex, string parentPath)
        {
            foreach (XmlSchemaAttribute attribute in complex.AttributeUses.Values)
            {
                if (attribute.Use == XmlSchemaUse.Prohibited)
                {
                    continue;
                }
                var name = attribute.QualifiedName;
                var path = parentPath + "/@" + Prefixes.Qualify(name.Namespace, name.Name);
                var type = attribute.AttributeSchemaType;
                yield return Node(name, path, SchemaNodeKind.Attribute, type is null ? "xs:string" : BuiltinName(type),
                    attribute.Use == XmlSchemaUse.Required ? 1 : 0, 1, false, false,
                    type is null ? null : FacetsOf(type), Documentation(attribute), []);
            }
        }

        private void WalkContent(XmlSchemaParticle? particle, string parentPath, decimal min, decimal max, bool isChoice,
            IReadOnlyList<XmlSchemaType> branch, List<SchemaNode> output)
        {
            switch (particle)
            {
                case XmlSchemaChoice choice:
                    var (cMin, cMax) = Occurs(choice, min, max);
                    var alternatives = choice.Items.Count > 1;
                    foreach (XmlSchemaParticle item in choice.Items)
                    {
                        WalkContent(item, parentPath, alternatives ? 0m : cMin, cMax, alternatives || isChoice, branch, output);
                    }
                    break;
                case XmlSchemaGroupBase group:
                    var (gMin, gMax) = Occurs(group, min, max);
                    foreach (XmlSchemaParticle item in group.Items)
                    {
                        WalkContent(item, parentPath, gMin, gMax, isChoice, branch, output);
                    }
                    break;
                case XmlSchemaGroupRef groupRef:
                    var (rMin, rMax) = Occurs(groupRef, min, max);
                    WalkContent(groupRef.Particle, parentPath, rMin, rMax, isChoice, branch, output);
                    break;
                case XmlSchemaElement element:
                    output.Add(BuildElement(element, parentPath, min, max, isChoice, branch));
                    break;
                case XmlSchemaAny any:
                    var (aMin, aMax) = Occurs(any, min, max);
                    output.Add(Node(new XmlQualifiedName("*", ""), parentPath + "/*", SchemaNodeKind.Element, "xs:anyType",
                        ToInt(aMin), ToMax(aMax), isChoice, false, null, null, []));
                    break;
            }
        }

        private static (decimal Min, decimal Max) Occurs(XmlSchemaParticle particle, decimal parentMin, decimal parentMax)
        {
            var max = particle.MaxOccursString == "unbounded" ? decimal.MaxValue : particle.MaxOccurs;
            var combinedMax = parentMax == decimal.MaxValue || max == decimal.MaxValue
                ? (parentMax == 0 || max == 0 ? 0 : decimal.MaxValue)
                : parentMax * max;
            return (parentMin * particle.MinOccurs, combinedMax);
        }

        private SchemaNode Node(XmlQualifiedName name, string path, SchemaNodeKind kind, string dataType,
            decimal min, decimal max, bool isChoice, bool recursive, SchemaFacets? facets, string? documentation,
            IReadOnlyList<SchemaNode> children) =>
            Node(name, path, kind, dataType, ToInt(min), ToMax(max), isChoice, recursive, facets, documentation, children);

        private static SchemaNode Node(XmlQualifiedName name, string path, SchemaNodeKind kind, string dataType,
            int min, int? max, bool isChoice, bool recursive, SchemaFacets? facets, string? documentation,
            IReadOnlyList<SchemaNode> children) =>
            new(name.Name, string.IsNullOrEmpty(name.Namespace) ? null : name.Namespace, path, kind, dataType,
                min, max, isChoice, recursive, [], facets, documentation, children);

        private static int ToInt(decimal value) => value >= int.MaxValue ? int.MaxValue : (int)value;

        private static int? ToMax(decimal value) => value == decimal.MaxValue ? null : ToInt(value);

        private XmlSchemaElement? GlobalFor(XmlSchemaElement element) =>
            element.RefName.IsEmpty ? null : set.GlobalElements[element.QualifiedName] as XmlSchemaElement;

        private static string? Documentation(XmlSchemaAnnotated? item)
        {
            if (item?.Annotation is null)
            {
                return null;
            }
            var parts = new List<string>();
            foreach (var entry in item.Annotation.Items)
            {
                if (entry is XmlSchemaDocumentation { Markup: not null } documentation)
                {
                    parts.Add(string.Concat(documentation.Markup.Where(n => n is not null).Select(n => n!.InnerText ?? n.Value)).Trim());
                }
            }
            var text = string.Join(" ", parts.Where(p => p.Length > 0));
            return text.Length == 0 ? null : string.Join(" ", text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }

        private static string BuiltinName(XmlSchemaType type)
        {
            if (type.Datatype is { Variety: not XmlSchemaDatatypeVariety.Atomic })
            {
                return "xs:string";
            }
            for (var current = type; current is not null; current = current.BaseXmlSchemaType)
            {
                if (current.QualifiedName.Namespace == XsdNamespace && current.QualifiedName.Name is not ("anyType" or "anySimpleType"))
                {
                    return "xs:" + current.QualifiedName.Name;
                }
            }
            return "xs:string";
        }

        private static SchemaFacets? FacetsOf(XmlSchemaType? type)
        {
            var enumeration = new List<string>();
            string? pattern = null, minInc = null, maxInc = null, minExc = null, maxExc = null;
            int? length = null, minLength = null, maxLength = null;

            for (var current = type; current is not null && current.QualifiedName.Namespace != XsdNamespace; current = current.BaseXmlSchemaType)
            {
                var facets = current switch
                {
                    XmlSchemaSimpleType { Content: XmlSchemaSimpleTypeRestriction r } => r.Facets,
                    XmlSchemaComplexType { ContentModel: XmlSchemaSimpleContent { Content: XmlSchemaSimpleContentRestriction r } } => r.Facets,
                    _ => null,
                };
                if (facets is null)
                {
                    continue;
                }
                var levelEnumeration = new List<string>();
                foreach (XmlSchemaFacet facet in facets)
                {
                    switch (facet)
                    {
                        case XmlSchemaEnumerationFacet: levelEnumeration.Add(facet.Value ?? ""); break;
                        case XmlSchemaPatternFacet: pattern ??= facet.Value; break;
                        case XmlSchemaLengthFacet: length ??= Parse(facet.Value); break;
                        case XmlSchemaMinLengthFacet: minLength ??= Parse(facet.Value); break;
                        case XmlSchemaMaxLengthFacet: maxLength ??= Parse(facet.Value); break;
                        case XmlSchemaMinInclusiveFacet: minInc ??= facet.Value; break;
                        case XmlSchemaMaxInclusiveFacet: maxInc ??= facet.Value; break;
                        case XmlSchemaMinExclusiveFacet: minExc ??= facet.Value; break;
                        case XmlSchemaMaxExclusiveFacet: maxExc ??= facet.Value; break;
                    }
                }
                if (enumeration.Count == 0)
                {
                    enumeration.AddRange(levelEnumeration);
                }
            }

            return enumeration.Count == 0 && pattern is null && length is null && minLength is null && maxLength is null
                && minInc is null && maxInc is null && minExc is null && maxExc is null
                ? null
                : new SchemaFacets(enumeration, pattern, length, minLength, maxLength, minInc, maxInc, minExc, maxExc);
        }

        private static int? Parse(string? value) => int.TryParse(value, out var parsed) ? parsed : null;
    }

    /// <summary>Reads only from inside one folder. Anything else, including http, is refused.</summary>
    private sealed class FolderRestrictedResolver(string folder) : XmlUrlResolver
    {
        private readonly string _root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;

        public override object? GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn)
        {
            if (!absoluteUri.IsFile)
            {
                throw new XmlException($"Only files inside '{folder}' may be loaded; '{absoluteUri}' was refused.");
            }
            var full = Path.GetFullPath(absoluteUri.LocalPath);
            var comparison = OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!full.StartsWith(_root, comparison))
            {
                throw new XmlException($"Only files inside '{folder}' may be loaded; '{full}' was refused.");
            }
            return base.GetEntity(absoluteUri, role, ofObjectToReturn);
        }
    }
}
