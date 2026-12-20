using System.Text;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Engines.Tests;

[TestFixture]
public class XslCompiledTransformEngineTests
{
    private const string Header = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\">";

    private static Stream Xml(string text) => new MemoryStream(Encoding.UTF8.GetBytes(text));

    private static async Task<ICompiledStylesheet> Compile(string xslt)
    {
        var result = await new XslCompiledTransformEngine().CompileAsync(xslt, CancellationToken.None);
        Assert.That(result.Succeeded, Is.True, string.Join("; ", result.Diagnostics.Select(d => d.Message)));
        return result.Stylesheet!;
    }

    [Test]
    public async Task TestTransformAsync_WhenStylesheetIsValid_ReturnsTextWithoutByteOrderMark()
    {
        // Arrange
        var stylesheet = await Compile($"{Header}<xsl:output method=\"xml\" encoding=\"UTF-8\"/><xsl:template match=\"/\"><out><xsl:value-of select=\"/in\"/></out></xsl:template></xsl:stylesheet>");

        // Act
        var result = await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml("<in>hi</in>"), new Dictionary<string, string>(), CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Output, Does.Contain("<out>hi</out>"));
        Assert.That(result.Output![0], Is.Not.EqualTo('\uFEFF'));
    }

    [Test]
    public async Task TestTransformAsync_WhenParametersGiven_PassesThemToTheStylesheet()
    {
        // Arrange
        var stylesheet = await Compile($"{Header}<xsl:param name=\"who\"/><xsl:template match=\"/\"><out><xsl:value-of select=\"$who\"/></out></xsl:template></xsl:stylesheet>");

        // Act
        var result = await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml("<in/>"), new Dictionary<string, string> { ["who"] = "Ada" }, CancellationToken.None);

        // Assert
        Assert.That(result.Output, Does.Contain("<out>Ada</out>"));
    }

    [Test]
    public async Task TestTransformAsync_WhenStylesheetUsesMessage_CapturesIt()
    {
        // Arrange
        var stylesheet = await Compile($"{Header}<xsl:template match=\"/\"><xsl:message>careful</xsl:message><out/></xsl:template></xsl:stylesheet>");

        // Act
        var result = await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml("<in/>"), new Dictionary<string, string>(), CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(result.Messages.Single(), Does.Contain("careful"));
    }

    [Test]
    public async Task TestCompileAsync_WhenStylesheetIsBroken_ReturnsZS4002WithLocation()
    {
        // Arrange
        var xslt = $"{Header}\n<xsl:template match=\"/\">\n<xsl:value-of select=\"((\"/>\n</xsl:template></xsl:stylesheet>";

        // Act
        var result = await new XslCompiledTransformEngine().CompileAsync(xslt, CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS4002"));
        Assert.That(result.Diagnostics.Single().Location?.Line, Is.GreaterThan(0));
    }

    [Test]
    public async Task TestTransformAsync_WhenStylesheetTerminates_ReturnsZS4003()
    {
        // Arrange
        var stylesheet = await Compile($"{Header}<xsl:template match=\"/\"><xsl:message terminate=\"yes\">stop</xsl:message></xsl:template></xsl:stylesheet>");

        // Act
        var result = await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml("<in/>"), new Dictionary<string, string>(), CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS4003"));
    }

    [Test]
    public async Task TestTransformAsync_WhenStylesheetCallsDocument_IsRefusedAtRunTime()
    {
        // Arrange
        var path = Path.GetTempFileName();
        File.WriteAllText(path, "<secret>top</secret>");
        try
        {
            var xslt = $"{Header}<xsl:template match=\"/\"><out><xsl:value-of select=\"document('{new Uri(path).AbsoluteUri}')/secret\"/></out></xsl:template></xsl:stylesheet>";
            var engine = new XslCompiledTransformEngine();
            var compiled = await Compile(xslt);

            // Act
            var result = await engine.TransformAsync(compiled, Xml("<in/>"), new Dictionary<string, string>(), CancellationToken.None);

            // Assert
            Assert.That(result.Succeeded, Is.False);
            Assert.That(result.Output, Is.Null);
            Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS4003"));
            Assert.That(result.Diagnostics.Single().Message, Does.Contain("document()").And.Contain("prohibited"));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Test]
    public async Task TestTransformAsync_WhenStylesheetHasScript_TheScriptDoesNotRun()
    {
        // Arrange
        const string xslt = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\" xmlns:msxsl=\"urn:schemas-microsoft-com:xslt\" xmlns:u=\"urn:u\">"
            + "<msxsl:script language=\"C#\" implements-prefix=\"u\">public string Run() { return \"ran\"; }</msxsl:script>"
            + "<xsl:template match=\"/\"><out><xsl:value-of select=\"u:Run()\"/></out></xsl:template></xsl:stylesheet>";
        var engine = new XslCompiledTransformEngine();
        var compiled = await Compile(xslt);

        // Act
        var result = await engine.TransformAsync(compiled, Xml("<in/>"), new Dictionary<string, string>(), CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Output, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS4003"));
    }

    [Test]
    public async Task TestTransformAsync_WhenInputHasDtd_ReturnsZS4007()
    {
        // Arrange
        var stylesheet = await Compile($"{Header}<xsl:template match=\"/\"><out/></xsl:template></xsl:stylesheet>");
        const string input = "<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>";

        // Act
        var result = await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml(input), new Dictionary<string, string>(), CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS4007"));
    }

    [Test]
    public async Task TestTransformAsync_WhenCancelled_StopsARunawayStylesheet()
    {
        // Arrange: nested loops over a big input finish only after a very long time; they must not hang the caller.
        var input = "<r>" + string.Concat(Enumerable.Repeat("<i/>", 3000)) + "</r>";
        var stylesheet = await Compile($"{Header}<xsl:template match=\"/\"><out><xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><x/></xsl:for-each></xsl:for-each></xsl:for-each></xsl:for-each></out></xsl:template></xsl:stylesheet>");
        using var cancellation = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));

        // Act
        var started = DateTime.UtcNow;
        var act = async () => await new XslCompiledTransformEngine().TransformAsync(stylesheet, Xml(input), new Dictionary<string, string>(), cancellation.Token);

        // Assert
        await Assert.CatchAsync<OperationCanceledException>(async () => await act());
        Assert.That(DateTime.UtcNow - started, Is.LessThan(TimeSpan.FromSeconds(10)));
    }

    [Test]
    public void TestSupportedVersions_WhenQueried_IsOnlyXslt10()
    {
        // Arrange
        var engine = new XslCompiledTransformEngine();

        // Act
        var versions = engine.SupportedVersions;

        // Assert
        Assert.That(versions, Is.EquivalentTo(new[] { XsltVersion.V1_0 }));
    }
}
