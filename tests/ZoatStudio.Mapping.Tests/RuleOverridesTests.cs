using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class RuleOverridesTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
    private const string Template = "<xsl:template match=\"*\" mode=\"r-box\"><Box/></xsl:template>";

    private static MappingDefinition Definition() => new(
        MappingDefinition.CurrentFormatVersion, "m", "M",
        new DocumentSpec("A", new Dictionary<string, string>(), null, []), new DocumentSpec("B", new Dictionary<string, string>(), null, []),
        new OutputOptions(),
        [
            new MappingRule("r-root", "B", RuleNode.Container, Children:
            [
                new MappingRule("r-box", "Box", RuleNode.Container),
                new MappingRule("r-name", "Name", RuleNode.Element, Value: new PathExpr("x")),
            ]),
        ], [], [], new UnmappedPaths([], []), []);

    [Test]
    public void TestSet_WhenFragmentIsAValidTemplateForAContainer_AddsTheOverrideWithTheTime()
    {
        // Arrange
        var definition = Definition();

        // Act
        var result = RuleOverrides.Set(definition, "r-box", "  " + Template + "\n", Now);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        var item = result.Definition.Overrides.Single();
        Assert.That((item.RuleId, item.Xslt, item.UpdatedAt), Is.EqualTo(("r-box", Template, (DateTimeOffset?)Now)));
        Assert.That(definition.Overrides, Is.Empty, "the original definition is not changed");
    }

    [Test]
    public void TestSet_WhenTheRuleAlreadyHasAnOverride_ReplacesItInPlace()
    {
        // Arrange
        var first = RuleOverrides.Set(Definition(), "r-root", Template.Replace("r-box", "r-root"), Now).Definition;
        var second = RuleOverrides.Set(first, "r-box", Template, Now).Definition;
        var changed = Template.Replace("<Box/>", "<Box>x</Box>");

        // Act
        var result = RuleOverrides.Set(second, "r-box", changed, Now.AddHours(1));

        // Assert
        Assert.That(result.Definition.Overrides.Select(o => o.RuleId), Is.EqualTo(new[] { "r-root", "r-box" }));
        Assert.That(result.Definition.Overrides[1].Xslt, Is.EqualTo(changed));
        Assert.That(result.Definition.Overrides[1].UpdatedAt, Is.EqualTo(Now.AddHours(1)));
    }

    [TestCase("r-missing", Template, "ZS2027")]
    [TestCase("r-name", Template, "ZS2027")]
    [TestCase("r-box", "<Box/>", "ZS2028")]
    [TestCase("r-box", "<xsl:template match=\"*\" mode=\"other\"><Box/></xsl:template>", "ZS2028")]
    [TestCase("r-box", "<xsl:template match=\"*\" mode=\"r-box\"><Box></xsl:template>", "ZS2028")]
    [TestCase("r-box", "<!DOCTYPE x [<!ENTITY e SYSTEM \"file:///etc/passwd\">]><xsl:template match=\"*\" mode=\"r-box\"/>", "ZS2028")]
    public void TestSet_WhenTheOverrideCannotBeUsed_ReturnsTheProblemAndTheSameDefinition(string ruleId, string xslt, string code)
    {
        // Arrange
        var definition = Definition();

        // Act
        var result = RuleOverrides.Set(definition, ruleId, xslt, Now);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Problem!.Code, Is.EqualTo(code));
        Assert.That(result.Definition, Is.SameAs(definition));
    }

    [Test]
    public void TestParseTemplate_WhenFragmentHasASpaceInXslText_KeepsTheSpaceAndDropsLayoutWhitespace()
    {
        // Arrange
        const string fragment = "<xsl:template match=\"*\" mode=\"r-box\">\n  <Box>\n    <xsl:value-of select=\"a\"/><xsl:text> </xsl:text><xsl:value-of select=\"b\"/>\n  </Box>\n</xsl:template>";

        // Act
        var (template, problem) = ZoatStudio.Core.Xml.XsltFragment.ParseTemplate(fragment, "r-box", []);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(template!.DescendantNodes().OfType<System.Xml.Linq.XText>().Select(t => t.Value), Is.EqualTo(new[] { " " }));
    }

    [Test]
    public void TestRemove_WhenTheRuleHasAnOverride_RemovesOnlyThatOne()
    {
        // Arrange
        var both = RuleOverrides.Set(RuleOverrides.Set(Definition(), "r-box", Template, Now).Definition, "r-root",
            Template.Replace("r-box", "r-root"), Now).Definition;

        // Act
        var result = RuleOverrides.Remove(both, "r-box");

        // Assert
        Assert.That(result.Definition.Overrides.Select(o => o.RuleId), Is.EqualTo(new[] { "r-root" }));
    }

    [Test]
    public void TestGeneratedTemplate_WhenStylesheetHasTheRule_ReturnsItWithoutPredeclaredNamespaces()
    {
        // Arrange
        var definition = Definition() with { Source = Definition().Source with { Namespaces = new Dictionary<string, string> { ["c"] = "urn:c" } } };
        const string stylesheet = """
            <xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:c="urn:c" xmlns:z="urn:z">
              <xsl:template match="/"><xsl:apply-templates select="c:A" mode="r-root"/></xsl:template>
              <xsl:template match="*" mode="r-box"><Box><xsl:value-of select="c:X"/><z:Y/></Box></xsl:template>
            </xsl:stylesheet>
            """;

        // Act
        var (xslt, problem) = RuleOverrides.GeneratedTemplate(stylesheet, definition, "r-box");

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(xslt, Does.StartWith("<xsl:template match=\"*\" mode=\"r-box\"").And.Not.Contain("xmlns:xsl").And.Not.Contain("xmlns:c="));
        Assert.That(xslt, Does.Contain("xmlns:z=\"urn:z\""), "a prefix the definition does not declare stays declared");
    }

    [Test]
    public void TestGeneratedTemplate_WhenTheRuleHasNoTemplate_ExplainsWhy()
    {
        // Arrange
        const string stylesheet = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"/>";

        // Act
        var (xslt, problem) = RuleOverrides.GeneratedTemplate(stylesheet, Definition(), "r-box");

        // Assert
        Assert.That(xslt, Is.Null);
        Assert.That(problem, Does.Contain("r-box").And.Contain("approved"));
    }
}
