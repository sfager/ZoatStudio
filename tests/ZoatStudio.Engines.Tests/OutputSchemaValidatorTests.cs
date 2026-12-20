namespace ZoatStudio.Engines.Tests;

[TestFixture]
public class OutputSchemaValidatorTests
{
    private const string Xsd = """
        <xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema">
          <xs:element name="a"><xs:complexType><xs:sequence>
            <xs:element name="n" type="xs:int" /><xs:element name="s" type="xs:string" />
          </xs:sequence></xs:complexType></xs:element>
        </xs:schema>
        """;

    [Test]
    public void TestValidate_WhenOutputIsValid_ReturnsNoDiagnostics()
    {
        // Arrange / Act
        var result = new OutputSchemaValidator().Validate("<a><n>1</n><s>x</s></a>", Xsd, null);

        // Assert
        Assert.That(result, Is.Empty);
    }

    [Test]
    public void TestValidate_WhenSeveralProblems_ReportsEveryOneNotJustTheFirst()
    {
        // Arrange / Act
        var result = new OutputSchemaValidator().Validate("<a><n>one</n><x/></a>", Xsd, null);

        // Assert
        Assert.That(result.Count, Is.GreaterThanOrEqualTo(2));
        Assert.That(result.Select(d => d.Code).Distinct(), Is.EqualTo(new[] { "ZS4005" }));
    }

    [Test]
    public void TestValidate_WhenRootIsNotDeclared_ReportsAProblem()
    {
        // Arrange / Act
        var result = new OutputSchemaValidator().Validate("<other/>", Xsd, null);

        // Assert
        Assert.That(result, Is.Not.Empty);
    }

    [Test]
    public void TestValidate_WhenSchemaIsBroken_ReturnsZS4008()
    {
        // Arrange / Act
        var result = new OutputSchemaValidator().Validate("<a/>", "<xs:schema", null);

        // Assert
        Assert.That(result.Single().Code, Is.EqualTo("ZS4008"));
    }

    [Test]
    public void TestValidate_WhenOutputIsNotXml_ReturnsZS4010()
    {
        // Arrange / Act
        var result = new OutputSchemaValidator().Validate("not xml", Xsd, null);

        // Assert
        Assert.That(result.Single().Code, Is.EqualTo("ZS4010"));
    }
}
