using System.Xml;
using System.Xml.Linq;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Mapping;

/// <summary>
/// Hand-written XSLT overrides for single rules. Pure functions over a definition, like <see cref="RuleReview"/>. An override
/// replaces the generated template of one container or repeat rule and stays in the definition, so regenerating and the AI
/// merge leave it alone. A bad fragment is returned as a problem and the definition is not changed.
/// </summary>
public static class RuleOverrides
{
    /// <summary>Adds or replaces the override of a rule. The fragment must be one xsl:template whose mode is the rule id.</summary>
    public static EditResult Set(MappingDefinition definition, string ruleId, string xslt, DateTimeOffset now)
    {
        var rule = RuleIds.All(definition.Rules).FirstOrDefault(r => r.Id == ruleId);
        if (rule is null)
        {
            return Fail(definition, MappingDiagnosticCodes.OverrideRule, $"Override refers to rule '{ruleId}', which does not exist.", ruleId);
        }
        if (rule.Node is not (RuleNode.Container or RuleNode.Repeat))
        {
            return Fail(definition, MappingDiagnosticCodes.OverrideRule,
                $"Only container and repeat rules have a template to override; '{ruleId}' is an {rule.Node.ToString().ToLowerInvariant()} rule.", ruleId);
        }
        var (_, problem) = XsltFragment.ParseTemplate(xslt, ruleId, Namespaces(definition));
        if (problem is not null)
        {
            return Fail(definition, MappingDiagnosticCodes.OverrideShape, $"Override for '{ruleId}': {problem}.", ruleId);
        }

        var item = new XsltOverride(ruleId, xslt.Trim(), now);
        var index = definition.Overrides.ToList().FindIndex(o => o.RuleId == ruleId);
        var overrides = definition.Overrides.ToList();
        if (index < 0)
        {
            overrides.Add(item);
        }
        else
        {
            overrides[index] = item;
        }
        return new EditResult(definition with { Overrides = overrides }, ruleId);
    }

    /// <summary>Removes the override of a rule, which returns it to generated output. A rule without an override is left as it is.</summary>
    public static EditResult Remove(MappingDefinition definition, string ruleId) =>
        new(definition with { Overrides = [.. definition.Overrides.Where(o => o.RuleId != ruleId)] }, ruleId);

    /// <summary>
    /// The template the generator wrote for a rule, cut out of the generated stylesheet as a fragment ready to edit. The prefixes the
    /// definition declares are left off, because fragments are read with them already declared.
    /// </summary>
    public static (string? Xslt, string? Problem) GeneratedTemplate(string generatedXslt, MappingDefinition definition, string ruleId)
    {
        XElement? template;
        try
        {
            var settings = SecureXml.CreateSettings();
            settings.IgnoreComments = false;   // the copy keeps the trace comments the generator wrote
            using var reader = XmlReader.Create(new StringReader(generatedXslt), settings);
            template = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Descendants(XName.Get("template", XsltFragment.XslNamespace))
                .FirstOrDefault(t => (string?)t.Attribute("mode") == ruleId);
        }
        catch (XmlException ex)
        {
            return (null, "the generated stylesheet is not readable: " + ex.Message);
        }
        if (template is null)
        {
            return (null, $"rule '{ruleId}' has no template in the generated stylesheet (it must be approved, or included as a suggestion, and be a container or repeat rule)");
        }

        var predeclared = Namespaces(definition).Where(p => p.Key.Length > 0).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        predeclared["xsl"] = XsltFragment.XslNamespace;
        return (WithoutPredeclared(template.ToString(), predeclared), null);
    }

    /// <summary>
    /// Removes the namespace declarations that fragments get for free from the opening tag only. LINQ to XML writes a declaration for
    /// every prefix a name uses, so the text is trimmed rather than the element.
    /// </summary>
    private static string WithoutPredeclared(string xml, Dictionary<string, string> predeclared)
    {
        var end = 0;
        for (char? quote = null; end < xml.Length; end++)
        {
            var c = xml[end];
            if (quote is null && c == '>')
            {
                break;
            }
            quote = quote is null ? (c is '"' or '\'' ? c : null) : (c == quote ? null : quote);
        }
        var tag = xml[..end];
        foreach (var (prefix, uri) in predeclared)
        {
            tag = tag.Replace($" xmlns:{prefix}=\"{uri}\"", "", StringComparison.Ordinal);
        }
        return tag + xml[end..];
    }

    private static IEnumerable<KeyValuePair<string, string>> Namespaces(MappingDefinition definition) =>
        definition.Source.Namespaces.Concat(definition.Target.Namespaces);

    private static EditResult Fail(MappingDefinition definition, string code, string message, string ruleId) =>
        new(definition, ruleId, new Diagnostic(Severity.Error, code, message, new DiagnosticLocation(RuleId: ruleId)));
}
