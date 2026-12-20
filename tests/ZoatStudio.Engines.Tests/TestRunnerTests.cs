using ZoatStudio.Core.Abstractions;

namespace ZoatStudio.Engines.Tests;

[TestFixture]
public class TestRunnerTests
{
    private static GenerationResult Result(string xslt, Dictionary<string, LineRange>? lines = null) =>
        new(xslt, [], lines ?? new Dictionary<string, LineRange>());

    private const string Good = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"><out><xsl:value-of select=\"/in\"/></out></xsl:template></xsl:stylesheet>";

    [Test]
    public async Task TestRunAsync_WhenOutputMatchesExpected_Passes()
    {
        // Arrange
        var runner = new TestRunner(new XslCompiledTransformEngine());

        // Act
        var run = await runner.RunAsync(Result(Good), [new XsltTestCase("one", "<in>x</in>", "<out>x</out>")], new TestRunOptions(), CancellationToken.None);

        // Assert
        Assert.That(run.Passed, Is.True);
        Assert.That(run.Cases.Single().Output, Does.Contain("<out>x</out>"));
    }

    [Test]
    public async Task TestRunAsync_WhenGenerationHasNoXslt_ReturnsItsErrorsAndRunsNothing()
    {
        // Arrange
        var failed = new GenerationResult(null, [new ZoatStudio.Core.Diagnostics.Diagnostic(ZoatStudio.Core.Diagnostics.Severity.Error, "ZS2024", "bad")], new Dictionary<string, LineRange>());

        // Act
        var run = await new TestRunner(new XslCompiledTransformEngine()).RunAsync(failed, [new XsltTestCase("one", "<in/>")], new TestRunOptions(), CancellationToken.None);

        // Assert
        Assert.That(run.Passed, Is.False);
        Assert.That(run.Cases, Is.Empty);
        Assert.That(run.CompileDiagnostics.Single().Code, Is.EqualTo("ZS2024"));
    }

    [Test]
    public async Task TestRunAsync_WhenCompileFails_MapsTheLineBackToTheSmallestEnclosingRule()
    {
        // Arrange
        var xslt = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\">\n"
            + "<xsl:template match=\"/\">\n"
            + "<xsl:value-of select=\"((\"/>\n"
            + "</xsl:template>\n</xsl:stylesheet>";
        var lines = new Dictionary<string, LineRange> { ["outer"] = new(2, 4), ["inner"] = new(3, 3) };

        // Act
        var run = await new TestRunner(new XslCompiledTransformEngine()).RunAsync(Result(xslt, lines), [], new TestRunOptions(), CancellationToken.None);

        // Assert
        Assert.That(run.Passed, Is.False);
        Assert.That(run.CompileDiagnostics.Single().Location?.RuleId, Is.EqualTo("inner"));
    }

    [Test]
    public async Task TestRunAsync_WhenACaseRunsTooLong_ReturnsZS4004AndContinues()
    {
        // Arrange
        var input = "<r>" + string.Concat(Enumerable.Repeat("<i/>", 3000)) + "</r>";
        var slow = "<xsl:stylesheet version=\"1.0\" xmlns:xsl=\"http://www.w3.org/1999/XSL/Transform\"><xsl:template match=\"/\"><out>"
            + "<xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><xsl:for-each select=\"//i\"><x/></xsl:for-each></xsl:for-each></xsl:for-each></xsl:for-each>"
            + "</out></xsl:template></xsl:stylesheet>";

        // Act
        var run = await new TestRunner(new XslCompiledTransformEngine()).RunAsync(Result(slow), [new XsltTestCase("slow", input)],
            new TestRunOptions(Timeout: TimeSpan.FromMilliseconds(300)), CancellationToken.None);

        // Assert
        Assert.That(run.Cases.Single().Passed, Is.False);
        Assert.That(run.Cases.Single().Diagnostics.Single().Code, Is.EqualTo("ZS4004"));
    }

    [Test]
    public async Task TestRunAsync_WhenCallerCancels_Throws()
    {
        // Arrange
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var act = async () => await new TestRunner(new XslCompiledTransformEngine()).RunAsync(Result(Good), [new XsltTestCase("one", "<in/>")], new TestRunOptions(), cancellation.Token);

        // Assert
        await Assert.CatchAsync<OperationCanceledException>(async () => await act());
    }
}
