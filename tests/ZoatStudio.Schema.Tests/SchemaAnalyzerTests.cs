using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.Schema.Tests;

[TestFixture]
public class SchemaAnalyzerTests
{
    private static SchemaInput Samples(params string[] xml) =>
        new([], xml.Select((x, i) => new SchemaSource($"s{i}.xml", x)).ToList());

    private static SchemaInput Xsd(string xsd, string? baseDirectory = null, string? root = null) =>
        new([new SchemaSource("a.xsd", xsd, baseDirectory)], [], root);

    [Test]
    public void TestAnalyze_WhenNoInput_ReturnsZS1010()
    {
        // Arrange
        var input = new SchemaInput([], []);

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1010"));
    }

    [TestCase("security/dtd.xml")]
    [TestCase("security/external-entity.xml")]
    public void TestAnalyze_WhenSampleHasDtd_RejectsWithZS1002(string file)
    {
        // Arrange
        var input = new SchemaInput([], [new SchemaSource(file, Fixtures.Read(file))]);

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Select(d => d.Code), Does.Contain("ZS1002"));
        Assert.That(result.Diagnostics.Single().Message, Does.Not.Contain("root:"));
    }

    [Test]
    public void TestAnalyze_WhenXsdHasDtd_RejectsWithZS1002()
    {
        // Arrange
        var input = Xsd(Fixtures.Read("security/xsd-with-dtd.xsd"));

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1002"));
    }

    [Test]
    public void TestAnalyze_WhenXmlIsMalformed_ReturnsZS1001WithLocation()
    {
        // Arrange
        var input = Samples("<a><b></a>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        var diagnostic = result.Diagnostics.Single();
        Assert.That(diagnostic.Code, Is.EqualTo("ZS1001"));
        Assert.That(diagnostic.Location?.Line, Is.EqualTo(1));
    }

    [Test]
    public void TestAnalyze_WhenDocumentExceedsLimit_ReturnsZS1001()
    {
        // Arrange
        var input = new SchemaInput([], [new SchemaSource("big.xml", "<a>" + new string('x', 200) + "</a>")], MaxCharactersInDocument: 50);

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1001"));
    }

    [Test]
    public void TestAnalyze_WhenXsdHasNoGlobalElement_ReturnsZS1005()
    {
        // Arrange
        var input = Xsd("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:complexType name="T" /></xs:schema>""");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1005"));
    }

    [Test]
    public void TestAnalyze_WhenXsdIsInvalid_ReturnsZS1003()
    {
        // Arrange
        var input = Xsd("""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="A" type="Missing" /></xs:schema>""");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model, Is.Null);
        Assert.That(result.Diagnostics.Select(d => d.Code), Does.Contain("ZS1003"));
    }

    [Test]
    public void TestAnalyze_WhenRootNamed_UsesThatElement()
    {
        // Arrange
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="A" type="xs:string" /><xs:element name="B" type="xs:int" />
            </xs:schema>
            """;

        // Act
        var result = new SchemaAnalyzer().Analyze(Xsd(xsd, root: "B"));

        // Assert
        Assert.That(result.Model!.Root.Name, Is.EqualTo("B"));
        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void TestAnalyze_WhenSeveralRootsAndNoneNamed_PicksFirstWithZS1006()
    {
        // Arrange
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:element name="A" type="xs:string" /><xs:element name="B" type="xs:int" />
            </xs:schema>
            """;

        // Act
        var result = new SchemaAnalyzer().Analyze(Xsd(xsd));

        // Assert
        Assert.That(result.Model!.Root.Name, Is.EqualTo("A"));
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1006"));
    }

    [Test]
    public void TestAnalyze_WhenImportCannotBeResolved_ReportsDiagnosticAndDoesNotRead()
    {
        // Arrange
        var folder = Fixtures.Path("schemas", "choice");
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:include schemaLocation="../../../../../../../etc/hosts" />
              <xs:element name="A" type="xs:string" />
            </xs:schema>
            """;

        // Act
        var result = new SchemaAnalyzer().Analyze(Xsd(xsd, folder));

        // Assert
        Assert.That(result.Diagnostics, Is.Not.Empty);
        Assert.That(result.Diagnostics.Select(d => d.Code), Has.All.Matches<string>(c => c is "ZS1003" or "ZS1004"));
    }

    [Test]
    public void TestAnalyze_WhenIncludedFileIsMissing_ReturnsDiagnosticWithoutThrowing()
    {
        // Arrange
        const string xsd = """
            <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
              <xs:include schemaLocation="nope.xsd" />
              <xs:element name="A" type="xs:string" />
            </xs:schema>
            """;

        // Act
        var result = new SchemaAnalyzer().Analyze(Xsd(xsd, Fixtures.Path("schemas", "choice")));

        // Assert
        Assert.That(result.Diagnostics, Is.Not.Empty);
        Assert.That(result.Diagnostics.Select(d => d.Code), Has.All.Matches<string>(c => c is "ZS1003" or "ZS1004"));
    }

    [Test]
    public void TestAnalyze_WhenInclusionInsideBaseDirectory_IsResolved()
    {
        // Arrange
        var folder = Path.Combine(Path.GetTempPath(), "zoat-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "types.xsd"),
                """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:simpleType name="Code"><xs:restriction base="xs:int" /></xs:simpleType></xs:schema>""");
            const string main = """
                <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
                  <xs:include schemaLocation="types.xsd" />
                  <xs:element name="A" type="Code" />
                </xs:schema>
                """;

            // Act
            var result = new SchemaAnalyzer().Analyze(Xsd(main, folder));

            // Assert
            Assert.That(result.Model!.Root.DataType, Is.EqualTo("xs:int"));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public void TestAnalyze_WhenSamplesDisagreeOnType_UsesStringAndReportsZS1007()
    {
        // Arrange
        var input = Samples("<a><n>12</n></a>", "<a><n>abc</n></a>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model!.Root.Children.Single().DataType, Is.EqualTo("xs:string"));
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1007"));
    }

    [Test]
    public void TestAnalyze_WhenIntAndDecimalSeen_WidensToDecimalWithoutDiagnostic()
    {
        // Arrange
        var input = Samples("<a><n>1</n></a>", "<a><n>1.5</n></a>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model!.Root.Children.Single().DataType, Is.EqualTo("xs:decimal"));
        Assert.That(result.Diagnostics, Is.Empty);
    }

    [Test]
    public void TestAnalyze_WhenElementMissingInOneSample_IsOptional()
    {
        // Arrange
        var input = Samples("<a><x>1</x><y>1</y></a>", "<a><x>2</x></a>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        var children = result.Model!.Root.Children;
        Assert.That(children.Single(c => c.Name == "x").MinOccurs, Is.EqualTo(1));
        Assert.That(children.Single(c => c.Name == "y").MinOccurs, Is.EqualTo(0));
    }

    [Test]
    public void TestAnalyze_WhenZeroAndOneSeen_InfersInt()
    {
        // Arrange
        var input = Samples("<a><f>0</f></a>", "<a><f>1</f></a>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model!.Root.Children.Single().DataType, Is.EqualTo("xs:int"));
    }

    [Test]
    public void TestAnalyze_WhenManyLongValues_KeepsFiveDistinctCutTo80()
    {
        // Arrange
        var xml = "<a>" + string.Concat(Enumerable.Range(0, 8).Select(i => $"<v>{i}{new string('z', 100)}</v>")) + "</a>";
        var input = Samples(xml, xml);

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        var values = result.Model!.Root.Children.Single().SampleValues;
        Assert.That(values, Has.Count.EqualTo(5));
        Assert.That(values, Has.All.Length.EqualTo(80));
        Assert.That(values.Distinct().Count(), Is.EqualTo(5));
    }

    [Test]
    public void TestAnalyze_WhenSamplesHaveDifferentRoots_SkipsLaterWithZS1008()
    {
        // Arrange
        var input = Samples("<a/>", "<b/>");

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model!.Root.Name, Is.EqualTo("a"));
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1008"));
    }

    [Test]
    public void TestAnalyze_WhenSampleHasElementOutsideXsd_ReportsZS1009AndKeepsXsdStructure()
    {
        // Arrange
        var input = new SchemaInput(
            [new SchemaSource("a.xsd", """<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="A"><xs:complexType><xs:sequence><xs:element name="B" type="xs:int" /></xs:sequence></xs:complexType></xs:element></xs:schema>""")],
            [new SchemaSource("a.xml", "<A><B>7</B><C>9</C></A>")]);

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        var root = result.Model!.Root;
        Assert.That(root.Children.Select(c => c.Name), Is.EqualTo(new[] { "B" }));
        Assert.That(root.Children[0].SampleValues, Is.EqualTo(new[] { "7" }));
        Assert.That(result.Model.Origin, Is.EqualTo(SchemaOrigin.XsdAndSamples));
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS1009"));
    }

    [Test]
    public void TestAnalyze_WhenRunTwice_GivesIdenticalOutline()
    {
        // Arrange
        var input = new SchemaInput(
            [new SchemaSource("source.xsd", Fixtures.Read("scenarios/namespaces/source.xsd"))],
            [new SchemaSource("source.xml", Fixtures.Read("scenarios/namespaces/source.xml"))]);

        // Act
        var first = SchemaOutlineWriter.Write(new SchemaAnalyzer().Analyze(input).Model!);
        var second = SchemaOutlineWriter.Write(new SchemaAnalyzer().Analyze(input).Model!);

        // Assert
        Assert.That(second, Is.EqualTo(first));
        Assert.That(first, Does.Not.Contain("\r"));
    }

    [Test]
    public void TestWrite_WhenSampleValuesExcluded_OmitsThem()
    {
        // Arrange
        var model = new SchemaAnalyzer().Analyze(Samples("<a><n>42</n></a>")).Model!;

        // Act
        var outline = SchemaOutlineWriter.Write(model, includeSampleValues: false);

        // Assert
        Assert.That(outline, Does.Not.Contain("e.g."));
        Assert.That(outline, Does.Contain("xs:int"));
    }

    [Test]
    public void TestAnalyze_WhenXsdHasDocumentation_KeepsItOnTheNode()
    {
        // Arrange
        var input = Xsd(Fixtures.Read("scenarios/namespaces/source.xsd"));

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        Assert.That(result.Model!.Root.Documentation, Is.EqualTo("A customer record."));
        Assert.That(result.Model.Root.Path, Is.EqualTo("/c:Customer"));
    }

    [Test]
    public void TestAnalyze_WhenXsdHasFacets_KeepsThem()
    {
        // Arrange
        var input = Xsd(Fixtures.Read("schemas/facets/schema.xsd"));

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        var children = result.Model!.Root.Children;
        Assert.That(children.Single(c => c.Name == "Status").Facets!.Enumeration, Is.EqualTo(new[] { "open", "closed" }));
        Assert.That(children.Single(c => c.Name == "Code").Facets!.Pattern, Is.EqualTo("[A-Z]{3}"));
        Assert.That(children.Single(c => c.Name == "Code").Facets!.MaxLength, Is.EqualTo(3));
    }

    [Test]
    public void TestAnalyze_WhenTypeIsRecursive_StopsAndFlagsIt()
    {
        // Arrange
        var input = Xsd(Fixtures.Read("schemas/recursive/schema.xsd"));

        // Act
        var result = new SchemaAnalyzer().Analyze(input);

        // Assert
        var inner = result.Model!.Root.Children.Single(c => c.Name == "Folder");
        Assert.That(inner.IsRecursive, Is.True);
        Assert.That(inner.Children, Is.Empty);
        Assert.That(inner.MaxOccurs, Is.Null);
    }
}
