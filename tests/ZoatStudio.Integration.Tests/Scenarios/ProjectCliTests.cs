using ZoatStudio.Cli.Commands;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>Runs the generate and test commands against a temporary copy of a project, so fixtures never gain generated files.</summary>
[TestFixture]
public class ProjectCliTests
{
    private string _folder = "";

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-project-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixtures.Path("projects", "customer-integration"), _folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    [Test]
    public async Task TestGenerate_WhenProjectIsValid_WritesTheXsltFile()
    {
        // Arrange
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await GenerateCommand.RunAsync(_folder, includeSuggested: false, output, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(0), error.ToString());
        var generated = Path.Combine(_folder, "generated", "customer-to-person.xslt");
        Assert.That(File.Exists(generated), Is.True);
        Assert.That(File.ReadAllText(generated), Does.Contain("rule r-fullname"));
        Assert.That(output.ToString(), Does.Contain("generated/customer-to-person.xslt"));
    }

    [Test]
    public async Task TestGenerate_WhenRunTwice_GivesIdenticalFiles()
    {
        // Arrange
        var generated = Path.Combine(_folder, "generated", "customer-to-person.xslt");
        await GenerateCommand.RunAsync(_folder, false, TextWriter.Null, TextWriter.Null, CancellationToken.None);
        var first = await File.ReadAllBytesAsync(generated);

        // Act
        await GenerateCommand.RunAsync(_folder, false, TextWriter.Null, TextWriter.Null, CancellationToken.None);
        var second = await File.ReadAllBytesAsync(generated);

        // Assert
        Assert.That(second, Is.EqualTo(first));
    }

    [Test]
    public async Task TestTest_WhenOutputMatches_PassesAndExitsZero()
    {
        // Arrange
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await TestCommand.RunAsync(_folder, includeSuggested: false, TimeSpan.FromSeconds(30), output, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(0), error.ToString());
        Assert.That(output.ToString(), Does.Contain("PASS customer-to-person/case-01"));
        Assert.That(output.ToString(), Does.Contain("All tests passed."));
    }

    [Test]
    public async Task TestTest_WhenOutputDiffers_FailsAndExitsOne()
    {
        // Arrange
        var expected = Path.Combine(_folder, "tests", "customer-to-person", "case-01.expected.xml");
        await File.WriteAllTextAsync(expected, (await File.ReadAllTextAsync(expected)).Replace("John Smith", "Jane Smith"));
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await TestCommand.RunAsync(_folder, false, TimeSpan.FromSeconds(30), output, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(output.ToString(), Does.Contain("FAIL customer-to-person/case-01"));
        Assert.That(error.ToString(), Does.Contain("ZS4006").And.Contain("/Person/FullName"));
    }

    [Test]
    public async Task TestTest_WhenOutputBreaksTheTargetSchema_ReportsZS4005Only()
    {
        // Arrange: a new required target element has no rule, so generation warns (ZS2026) but still runs, and the output is invalid.
        var schema = Path.Combine(_folder, "schemas", "person.xsd");
        var xsd = await File.ReadAllTextAsync(schema);
        Assert.That(xsd, Does.Contain("<xs:element name=\"FullName\" type=\"xs:string\" />"));
        await File.WriteAllTextAsync(schema, xsd.Replace("<xs:element name=\"FullName\" type=\"xs:string\" />",
            "<xs:element name=\"FullName\" type=\"xs:string\" /><xs:element name=\"Extra\" type=\"xs:string\" />"));
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await TestCommand.RunAsync(_folder, false, TimeSpan.FromSeconds(30), output, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("warning ZS2026"));
        Assert.That(error.ToString(), Does.Contain("error ZS4005"));
        Assert.That(error.ToString(), Does.Not.Contain("ZS2025"));
        Assert.That(output.ToString(), Does.Contain("FAIL customer-to-person/case-01"));
    }

    [Test]
    public async Task TestGenerate_WhenMappingFileIsInvalid_ReportsTheSchemaViolationAndExitsOne()
    {
        // Arrange
        var mapping = Path.Combine(_folder, "mappings", "customer-to-person.mapping.json");
        await File.WriteAllTextAsync(mapping, (await File.ReadAllTextAsync(mapping)).Replace("\"element\"", "\"blob\""));
        var error = new StringWriter();

        // Act
        var exit = await GenerateCommand.RunAsync(_folder, false, TextWriter.Null, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS2001").And.Contain("/rules/0/children/0/node"));
        Assert.That(Directory.Exists(Path.Combine(_folder, "generated")), Is.False);
    }

    [Test]
    public async Task TestGenerate_WhenFolderHasNoManifest_ReportsZS2040()
    {
        // Arrange
        var empty = Path.Combine(_folder, "schemas");
        var error = new StringWriter();

        // Act
        var exit = await GenerateCommand.RunAsync(empty, false, TextWriter.Null, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS2040"));
    }

    [Test]
    public async Task TestGenerate_WhenMappingPathEscapesTheProject_ReportsZS2044()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest)).Replace("mappings/customer-to-person.mapping.json", "../outside.mapping.json"));
        var error = new StringWriter();

        // Act
        var exit = await GenerateCommand.RunAsync(_folder, false, TextWriter.Null, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS2044"));
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (var directory in Directory.GetDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }
}
