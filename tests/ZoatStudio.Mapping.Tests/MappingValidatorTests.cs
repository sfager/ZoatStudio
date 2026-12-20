using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Schema;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class MappingValidatorTests
{
    private const string SourceXsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Customer"><xs:complexType><xs:sequence>
            <xs:element name="First" type="xs:string" />
            <xs:element name="Last" type="xs:string" />
            <xs:element name="Note" type="xs:string" minOccurs="0" />
            <xs:element name="Tag" type="xs:string" minOccurs="0" maxOccurs="unbounded" />
          </xs:sequence></xs:complexType></xs:element>
        </xs:schema>
        """;

    private const string TargetXsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="Person"><xs:complexType><xs:sequence>
            <xs:element name="Name" type="xs:string" />
            <xs:element name="Comment" type="xs:string" minOccurs="0" />
            <xs:element name="Tags" minOccurs="0"><xs:complexType><xs:sequence>
              <xs:element name="Tag" type="xs:string" minOccurs="0" maxOccurs="unbounded" />
            </xs:sequence></xs:complexType></xs:element>
          </xs:sequence><xs:attribute name="kind" type="xs:string" /></xs:complexType></xs:element>
        </xs:schema>
        """;

    private static readonly SchemaModel Source = Analyze(SourceXsd, "Customer");
    private static readonly SchemaModel Target = Analyze(TargetXsd, "Person");

    private static SchemaModel Analyze(string xsd, string root)
    {
        var result = new SchemaAnalyzer().Analyze(new SchemaInput([new SchemaSource("s.xsd", xsd)], [], root));
        Assert.That(result.Model, Is.Not.Null);
        return result.Model!;
    }

    private static MappingRule Element(string id, string target, ValueExpr value) => new(id, target, RuleNode.Element, Value: value);

    private static MappingDefinition Valid() => new(
        MappingDefinition.CurrentFormatVersion, "test", "Test",
        new DocumentSpec("Customer", new Dictionary<string, string>(), null, []),
        new DocumentSpec("Person", new Dictionary<string, string>(), null, []),
        new OutputOptions(), 
        [new MappingRule("r-root", "Person", RuleNode.Container, Context: "/Customer", Children:
        [
            Element("r-name", "Name", new ConcatExpr([new PathExpr("First"), new PathExpr("Last")], " ")),
        ])],
        [], [], new UnmappedPaths([], []), []);

    private static MappingDefinition WithChildren(MappingDefinition d, params MappingRule[] extra) =>
        d with { Rules = [d.Rules[0] with { Children = [.. d.Rules[0].Children!, .. extra] }] };

    private static IReadOnlyList<Diagnostic> Validate(MappingDefinition d) => new MappingValidator().Validate(d, Source, Target);

    private static void AssertCode(MappingDefinition d, string code, Severity severity = Severity.Error)
    {
        var all = Validate(d);
        Assert.That(all.Any(x => x.Code == code && x.Severity == severity), Is.True,
            $"expected {severity} {code}; got: " + string.Join(" | ", all.Select(x => $"{x.Severity} {x.Code} {x.Message}")));
    }

    [Test]
    public void TestValidate_WhenDefinitionIsCorrect_ReturnsNothing()
    {
        // Arrange
        var definition = Valid();

        // Act
        var diagnostics = Validate(definition);

        // Assert
        Assert.That(diagnostics, Is.Empty, string.Join(" | ", diagnostics.Select(d => d.Message)));
    }

    [Test]
    public void TestValidate_WhenRuleIdIsDuplicated_ReportsZS2010()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-name", "Comment", new PathExpr("Note")));

        // Act / Assert
        AssertCode(definition, "ZS2010");
    }

    [Test]
    public void TestValidate_WhenRuleIdIsNotAnXmlName_ReportsZS2009()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("1 bad", "Comment", new PathExpr("Note")));

        // Act / Assert
        AssertCode(definition, "ZS2009");
    }

    [Test]
    public void TestValidate_WhenSourcePathDoesNotExist_ReportsZS2024OnTheRule()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new PathExpr("Missing")));

        // Act
        var diagnostic = Validate(definition).Single(d => d.Code == "ZS2024");

        // Assert
        Assert.That(diagnostic.Location?.RuleId, Is.EqualTo("r-comment"));
        Assert.That(diagnostic.Message, Does.Contain("Missing"));
    }

    [Test]
    public void TestValidate_WhenTargetDoesNotExist_ReportsZS2025()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-x", "Nope", new PathExpr("Note")));

        // Act / Assert
        AssertCode(definition, "ZS2025");
    }

    [Test]
    public void TestValidate_WhenRepeatHasNoForEach_ReportsZS2012()
    {
        // Arrange
        var definition = WithChildren(Valid(), new MappingRule("r-tags", "Tags", RuleNode.Repeat));

        // Act / Assert
        AssertCode(definition, "ZS2012");
    }

    [Test]
    public void TestValidate_WhenForEachOnNonRepeat_WarnsZS2012()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new PathExpr("Note")) with { ForEach = "Tag" });

        // Act / Assert
        AssertCode(definition, "ZS2012", Severity.Warning);
    }

    [Test]
    public void TestValidate_WhenAttributeTargetLacksAt_ReportsZS2014()
    {
        // Arrange
        var definition = WithChildren(Valid(), new MappingRule("r-kind", "kind", RuleNode.Attribute, Value: new ConstExpr("x")));

        // Act / Assert
        AssertCode(definition, "ZS2014");
    }

    [Test]
    public void TestValidate_WhenContainerHasAValue_WarnsZS2011()
    {
        // Arrange
        var definition = WithChildren(Valid(), new MappingRule("r-tags", "Tags", RuleNode.Container, Value: new ConstExpr("x")));

        // Act / Assert
        AssertCode(definition, "ZS2011", Severity.Warning);
    }

    [Test]
    public void TestValidate_WhenLookupTableIsUndeclared_ReportsZS2022()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new LookupExpr("codes", new PathExpr("Note"))));

        // Act / Assert
        AssertCode(definition, "ZS2022");
    }

    [Test]
    public void TestValidate_WhenParameterIsUndeclared_ReportsZS2023()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new ParamExpr("who")));

        // Act / Assert
        AssertCode(definition, "ZS2023");
    }

    [Test]
    public void TestValidate_WhenParameterNameIsRepeated_ReportsZS2031()
    {
        // Arrange
        var definition = Valid() with { Parameters = [new StylesheetParameter("p", "string"), new StylesheetParameter("p", "string")] };

        // Act / Assert
        AssertCode(definition, "ZS2031");
    }

    [Test]
    public void TestValidate_WhenFunctionIsUnknown_ReportsZS2021()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new FuncExpr("shout", [new PathExpr("Note")])));

        // Act / Assert
        AssertCode(definition, "ZS2021");
    }

    [Test]
    public void TestValidate_WhenFunctionHasWrongArgumentCount_ReportsZS2021()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new FuncExpr("upper", [new PathExpr("Note"), new PathExpr("Note")])));

        // Act / Assert
        AssertCode(definition, "ZS2021");
    }

    [Test]
    public void TestValidate_WhenXsltOnePointZeroNeedsAConstantArgument_ReportsZS2020()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment",
            new FuncExpr("padLeft", [new PathExpr("Note"), new PathExpr("First"), new ConstExpr("0")])));

        // Act / Assert
        AssertCode(definition, "ZS2020");
    }

    [Test]
    public void TestValidate_WhenEmitWhenIsNotXPath_ReportsZS2030()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "Comment", new PathExpr("Note")) with { EmitWhen = "Note =" });

        // Act / Assert
        AssertCode(definition, "ZS2030");
    }

    [Test]
    public void TestValidate_WhenRequiredTargetHasNoRule_WarnsZS2026()
    {
        // Arrange
        var definition = Valid() with { Rules = [Valid().Rules[0] with { Children = [] }] };

        // Act / Assert
        AssertCode(definition, "ZS2026", Severity.Warning);
    }

    [Test]
    public void TestValidate_WhenThereAreTwoTopLevelRules_ReportsZS2016()
    {
        // Arrange
        var definition = Valid() with { Rules = [Valid().Rules[0], Valid().Rules[0] with { Id = "r-two" }] };

        // Act / Assert
        AssertCode(definition, "ZS2016");
    }

    [Test]
    public void TestValidate_WhenTopLevelRuleIsNotAContainer_ReportsZS2017()
    {
        // Arrange
        var definition = Valid() with { Rules = [Valid().Rules[0] with { Node = RuleNode.Element, Children = null, Value = new ConstExpr("x") }] };

        // Act / Assert
        AssertCode(definition, "ZS2017");
    }

    [Test]
    public void TestValidate_WhenTargetUsesAnUndeclaredPrefix_ReportsZS2015()
    {
        // Arrange
        var definition = WithChildren(Valid(), Element("r-comment", "p:Comment", new PathExpr("Note")));

        // Act / Assert
        AssertCode(definition, "ZS2015");
    }

    [Test]
    public void TestValidate_WhenNamespacesDeclareADefaultPrefix_ReportsZS2018()
    {
        // Arrange
        var definition = Valid() with { Source = Valid().Source with { Namespaces = new Dictionary<string, string> { [""] = "urn:x" } } };

        // Act / Assert
        AssertCode(definition, "ZS2018");
    }

    [Test]
    public void TestValidate_WhenOneAPrefixMeansTwoNamespaces_ReportsZS2019()
    {
        // Arrange
        var definition = Valid() with
        {
            Source = Valid().Source with { Namespaces = new Dictionary<string, string> { ["a"] = "urn:one" } },
            Target = Valid().Target with { Namespaces = new Dictionary<string, string> { ["a"] = "urn:two" } },
        };

        // Act / Assert
        AssertCode(definition, "ZS2019");
    }

    [Test]
    public void TestValidate_WhenOverrideNamesAMissingRule_ReportsZS2027()
    {
        // Arrange
        var definition = Valid() with { Overrides = [new XsltOverride("r-none", "<xsl:template match=\"*\" mode=\"r-none\"/>")] };

        // Act / Assert
        AssertCode(definition, "ZS2027");
    }

    [Test]
    public void TestValidate_WhenOverrideIsOnAnElementRule_ReportsZS2027()
    {
        // Arrange
        var definition = Valid() with { Overrides = [new XsltOverride("r-name", "<xsl:template match=\"*\" mode=\"r-name\"/>")] };

        // Act / Assert
        AssertCode(definition, "ZS2027");
    }

    [TestCase("<xsl:template match=\"*\" mode=\"other\"/>")]
    [TestCase("<xsl:template match=\"*\" mode=\"r-root\"/><xsl:template match=\"x\" mode=\"r-root\"/>")]
    [TestCase("<xsl:template match=\"*\" mode=\"r-root\">")]
    [TestCase("<!DOCTYPE a [<!ENTITY x \"y\">]><xsl:template match=\"*\" mode=\"r-root\">&x;</xsl:template>")]
    public void TestValidate_WhenOverrideFragmentIsWrong_ReportsZS2028(string fragment)
    {
        // Arrange
        var definition = Valid() with { Overrides = [new XsltOverride("r-root", fragment)] };

        // Act / Assert
        AssertCode(definition, "ZS2028");
    }

    [Test]
    public void TestValidate_WhenOverrideIsCorrect_ReportsNothing()
    {
        // Arrange
        var definition = Valid() with { Overrides = [new XsltOverride("r-root", "<xsl:template match=\"*\" mode=\"r-root\"><Person><Name>x</Name></Person></xsl:template>")] };

        // Act
        var diagnostics = Validate(definition);

        // Assert
        Assert.That(diagnostics, Is.Empty, string.Join(" | ", diagnostics.Select(d => d.Message)));
    }
}
