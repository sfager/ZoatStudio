namespace ZoatStudio.Engines.Tests;

[TestFixture]
public class XmlDiffTests
{
    private static IReadOnlyList<XmlDifference> Diff(string expected, string actual) =>
        XmlDiff.Compare(XmlDiff.Parse(expected), XmlDiff.Parse(actual));

    [Test]
    public void TestCompare_WhenOnlyWhitespaceAttributeOrderAndPrefixesDiffer_ReportsNothing()
    {
        // Arrange
        const string expected = "<a xmlns:p=\"urn:x\" b=\"1\" c=\"2\"><p:child>  text  </p:child></a>";
        const string actual = "<a c=\"2\" b=\"1\" xmlns:q=\"urn:x\">\n  <q:child>text</q:child>\n</a>";

        // Act
        var differences = Diff(expected, actual);

        // Assert
        Assert.That(differences, Is.Empty);
    }

    [Test]
    public void TestCompare_WhenTextDiffers_ReportsThePath()
    {
        // Arrange / Act
        var differences = Diff("<a><b>1</b><b>2</b></a>", "<a><b>1</b><b>3</b></a>");

        // Assert
        Assert.That(differences.Single().Path, Is.EqualTo("/a/b[2]"));
        Assert.That(differences.Single().Message, Does.Contain("expected text '2' but found '3'"));
    }

    [Test]
    public void TestCompare_WhenElementsMissingOrExtra_ReportsEach()
    {
        // Arrange / Act
        var differences = Diff("<a><b/><c/></a>", "<a><b/><d/><e/></a>");

        // Assert
        Assert.That(differences.Select(d => d.Path), Is.EqualTo(new[] { "/a/c", "/a/e" }));
    }

    [Test]
    public void TestCompare_WhenAttributesDiffer_ReportsMissingChangedAndUnexpected()
    {
        // Arrange / Act
        var differences = Diff("<a x=\"1\" y=\"2\"/>", "<a x=\"9\" z=\"3\"/>");

        // Assert
        Assert.That(differences.Select(d => d.Path), Is.EqualTo(new[] { "/a/@x", "/a/@y", "/a/@z" }));
    }

    [Test]
    public void TestCompare_WhenNamespacesDiffer_ReportsTheElement()
    {
        // Arrange / Act
        var differences = Diff("<a xmlns=\"urn:one\"/>", "<a xmlns=\"urn:two\"/>");

        // Assert
        Assert.That(differences, Has.Count.EqualTo(1));
    }
}
