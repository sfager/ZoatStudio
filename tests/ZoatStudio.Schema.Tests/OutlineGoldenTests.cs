using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema.Tests;

[TestFixture]
public class OutlineGoldenTests
{
    private static SchemaResult Analyze(string[] xsd, string[] xml, string? root = null)
    {
        var input = new SchemaInput(
            xsd.Select(p => new SchemaSource(Path.GetFileName(p), File.ReadAllText(Fixtures.Path(p)), Path.GetDirectoryName(Fixtures.Path(p)))).ToList(),
            xml.Select(p => new SchemaSource(Path.GetFileName(p), File.ReadAllText(Fixtures.Path(p)))).ToList(),
            root);
        return new SchemaAnalyzer().Analyze(input);
    }

    [TestCase("scenarios/nested-restructure", true, true)]
    [TestCase("scenarios/nested-restructure", false, true)]
    [TestCase("scenarios/attributes-elements", false, true)]
    [TestCase("scenarios/repeating-collection", false, true)]
    [TestCase("scenarios/namespaces", true, true)]
    [TestCase("scenarios/namespaces", false, true)]
    [TestCase("schemas/choice", true, false)]
    [TestCase("schemas/type-extension", true, false)]
    [TestCase("schemas/recursive", true, false)]
    [TestCase("schemas/facets", true, false)]
    public void TestOutline_WhenFixtureAnalyzed_MatchesGolden(string folder, bool useXsd, bool useXml)
    {
        // Arrange
        var xsdFile = useXsd ? new[] { Directory.Exists(Fixtures.Path(folder)) && File.Exists(Fixtures.Path(folder, "source.xsd")) ? $"{folder}/source.xsd" : $"{folder}/schema.xsd" } : [];
        var xmlFile = useXml ? new[] { $"{folder}/source.xml" } : [];
        var suffix = (useXsd, useXml) switch { (true, true) => "xsd+xml", (true, false) => "xsd", _ => "xml" };

        // Act
        var result = Analyze(xsdFile, xmlFile);

        // Assert
        Assert.That(result.Model, Is.Not.Null, string.Join("; ", result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        var outline = SchemaOutlineWriter.Write(result.Model!);
        var diagnostics = string.Concat(result.Diagnostics.Select(d => $"# {d.Severity} {d.Code}: {d.Message}\n"));
        Fixtures.AssertGolden(diagnostics + outline, folder, $"outline.{suffix}.txt");
    }
}
