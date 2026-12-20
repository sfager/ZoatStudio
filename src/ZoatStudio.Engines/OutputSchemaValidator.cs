using System.Xml;
using System.Xml.Schema;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Xml;

namespace ZoatStudio.Engines;

/// <summary>Validates transform output against the target XSD, collecting every problem rather than stopping at the first.</summary>
public sealed class OutputSchemaValidator
{
    public IReadOnlyList<Diagnostic> Validate(string outputXml, string xsd, string? xsdBaseDirectory)
    {
        var diagnostics = new List<Diagnostic>();
        var set = new XmlSchemaSet { XmlResolver = xsdBaseDirectory is null ? null : new FolderRestrictedResolver(xsdBaseDirectory) };
        set.ValidationEventHandler += (_, e) => diagnostics.Add(
            new Diagnostic(Severity.Error, EngineDiagnosticCodes.TargetSchemaNotLoadable, "Target schema: " + e.Message));
        try
        {
            var baseUri = xsdBaseDirectory is null ? null : new Uri(Path.Combine(Path.GetFullPath(xsdBaseDirectory), "target.xsd")).AbsoluteUri;
            using var schemaReader = SecureXml.CreateReader(xsd, baseUri);
            set.Add(null, schemaReader);
            set.Compile();
        }
        catch (Exception ex) when (ex is XmlException or XmlSchemaException)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, EngineDiagnosticCodes.TargetSchemaNotLoadable, "Target schema could not be loaded: " + ex.Message));
        }
        if (diagnostics.Count > 0)
        {
            return diagnostics;
        }

        var settings = SecureXml.CreateSettings();
        settings.ValidationType = ValidationType.Schema;
        settings.Schemas = set;
        settings.ValidationFlags = XmlSchemaValidationFlags.ReportValidationWarnings | XmlSchemaValidationFlags.ProcessIdentityConstraints;
        settings.ValidationEventHandler += (_, e) => diagnostics.Add(new Diagnostic(Severity.Error, EngineDiagnosticCodes.OutputSchemaViolation, e.Message,
            new DiagnosticLocation(Line: e.Exception?.LineNumber > 0 ? e.Exception.LineNumber : null, Column: e.Exception?.LinePosition > 0 ? e.Exception.LinePosition : null)));
        try
        {
            using var reader = XmlReader.Create(new StringReader(outputXml), settings);
            while (reader.Read())
            {
            }
        }
        catch (XmlException ex)
        {
            diagnostics.Add(new Diagnostic(Severity.Error, EngineDiagnosticCodes.OutputNotXml, "The output is not well-formed XML: " + ex.Message));
        }
        return diagnostics;
    }
}
