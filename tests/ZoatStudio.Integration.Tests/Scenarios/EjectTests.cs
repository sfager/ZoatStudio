using ZoatStudio.Cli.Commands;
using ZoatStudio.Core.Projects;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>Eject to XSLT on a temporary copy of the sample project: the file, the manifest, and what Generate and Test do afterwards.</summary>
[TestFixture]
public class EjectTests
{
    private string _folder = "";
    private readonly ProjectStore _store = new(new ZoatStudio.Mapping.MappingSerializer(new JsonSchemaNetValidator()));

    private string EjectedFile => Path.Combine(_folder, "ejected", "customer-to-person.xslt");

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-eject-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixtures.Path("projects", "customer-integration"), _folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private async Task<ZoatStudioProject> OpenAsync() => (await _store.OpenAsync(_folder, CancellationToken.None)).Project!;

    [Test]
    public async Task TestEjectAsync_WhenTheMappingGenerates_WritesTheFileRecordsItInTheManifestAndReopens()
    {
        // Arrange
        var project = await OpenAsync();
        var untouched = await File.ReadAllTextAsync(project.ManifestFile);

        // Act
        var result = await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);

        // Assert
        Assert.That(result.Diagnostics.Select(d => d.Code), Is.EqualTo(new[] { "ZS2061" }));
        var text = await File.ReadAllTextAsync(EjectedFile);
        Assert.That(text, Does.Contain("mode=\"r-person\"").And.Contain("maintained by hand").And.Not.Contain("Edit the mapping or add an override"));
        Assert.That(untouched, Does.Not.Contain("ejected"), "a manifest that was never ejected has no ejected member");
        Assert.That(await File.ReadAllTextAsync(project.ManifestFile), Does.Contain("\"ejected\"").And.Contain("ejected/customer-to-person.xslt"));
        var reopened = await OpenAsync();
        Assert.That(reopened.Manifest.EjectedPath("customer-to-person"), Is.EqualTo("ejected/customer-to-person.xslt"));
        Assert.That(result.Project!.Manifest.EjectedPath("customer-to-person"), Is.EqualTo("ejected/customer-to-person.xslt"));
    }

    [Test]
    public async Task TestEjectAsync_WhenTheMappingHasAnOverride_TheFileHoldsTheOverrideText()
    {
        // Arrange
        var project = await OpenAsync();
        var mapping = project.Mappings[0];
        var withOverride = ZoatStudio.Mapping.RuleOverrides.Set(mapping.Definition, "r-location",
            "<xsl:template match=\"*\" mode=\"r-location\"><Location><StreetAddress>by hand</StreetAddress></Location></xsl:template>", DateTimeOffset.UnixEpoch).Definition;
        project = ZoatStudio.Projects.ProjectEditor.WithDefinition(project, mapping.Definition.Id, withOverride);

        // Act
        await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);

        // Assert
        Assert.That(await File.ReadAllTextAsync(EjectedFile), Does.Contain("by hand"));
    }

    [Test]
    public async Task TestEjectAsync_WhenTheMappingAlreadyHasAnEjectedFileOnDisk_RefusesAndLeavesTheFileAlone()
    {
        // Arrange
        var project = await OpenAsync();
        Directory.CreateDirectory(Path.GetDirectoryName(EjectedFile)!);
        await File.WriteAllTextAsync(EjectedFile, "mine");

        // Act
        var result = await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);

        // Assert
        Assert.That(result.Project, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2062"));
        Assert.That(await File.ReadAllTextAsync(EjectedFile), Is.EqualTo("mine"));
        Assert.That(await File.ReadAllTextAsync(project.ManifestFile), Does.Not.Contain("ejected"));
    }

    [Test]
    public async Task TestEjectAsync_WhenTheMappingDoesNotGenerate_RefusesWithZS2063AndWritesNothing()
    {
        // Arrange
        var project = await OpenAsync();
        var mapping = project.Mappings[0];
        var broken = mapping.Definition with { Rules = [mapping.Definition.Rules[0] with { Children = [new ZoatStudio.Core.Mapping.MappingRule("r-bad", "Nope", ZoatStudio.Core.Mapping.RuleNode.Element, Value: new ZoatStudio.Core.Mapping.PathExpr("Missing"))] }] };
        project = ProjectEditor.WithDefinition(project, mapping.Definition.Id, broken);

        // Act
        var result = await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);

        // Assert
        Assert.That(result.Project, Is.Null);
        Assert.That(result.Diagnostics.First().Code, Is.EqualTo("ZS2063"));
        Assert.That(File.Exists(EjectedFile), Is.False);
    }

    [Test]
    public async Task TestEjectAsync_WhenAlreadyEjected_RefusesWithZS2063()
    {
        // Arrange
        var project = (await ProjectPipeline.EjectAsync(_store, await OpenAsync(), (await OpenAsync()).Mappings[0], CancellationToken.None)).Project!;

        // Act
        var result = await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);

        // Assert
        Assert.That(result.Project, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2063"));
    }

    [Test]
    public async Task TestGenerate_WhenTheMappingIsEjected_KeepsTheHandEditedFileAndWritesNothingNew()
    {
        // Arrange
        var project = await OpenAsync();
        await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);
        await File.AppendAllTextAsync(EjectedFile, "<!-- my change -->\n");
        var before = await File.ReadAllBytesAsync(EjectedFile);
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await GenerateCommand.RunAsync(_folder, includeSuggested: false, output, error, CancellationToken.None);

        // Assert
        Assert.That(exit, Is.EqualTo(0), error.ToString());
        Assert.That(output.ToString(), Does.Contain("ejected, kept ejected/customer-to-person.xslt"));
        Assert.That(await File.ReadAllBytesAsync(EjectedFile), Is.EqualTo(before));
        Assert.That(File.Exists(Path.Combine(_folder, "generated", "customer-to-person.xslt")), Is.False);
    }

    [Test]
    public async Task TestTest_WhenTheMappingIsEjected_RunsTheHandMaintainedFile()
    {
        // Arrange
        var project = await OpenAsync();
        await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);
        var passing = await RunTestsAsync();
        await File.WriteAllTextAsync(EjectedFile, (await File.ReadAllTextAsync(EjectedFile)).Replace("<FullName>", "<FullNameX>").Replace("</FullName>", "</FullNameX>"));

        // Act
        var failing = await RunTestsAsync();

        // Assert
        Assert.That(passing.Exit, Is.EqualTo(0), passing.Error);
        Assert.That(passing.Output, Does.Contain("PASS customer-to-person/case-01"));
        Assert.That(failing.Exit, Is.EqualTo(1), "the edited file is what runs, not a regenerated stylesheet");
        Assert.That(failing.Output, Does.Contain("FAIL customer-to-person/case-01"));
    }

    [Test]
    public async Task TestTest_WhenTheEjectedFileWasDeleted_ReportsZS2062()
    {
        // Arrange
        var project = await OpenAsync();
        await ProjectPipeline.EjectAsync(_store, project, project.Mappings[0], CancellationToken.None);
        File.Delete(EjectedFile);

        // Act
        var result = await RunTestsAsync();

        // Assert
        Assert.That(result.Exit, Is.Not.EqualTo(0));
        Assert.That(result.Error, Does.Contain("ZS2062"));
    }

    private async Task<(int Exit, string Output, string Error)> RunTestsAsync()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        var exit = await TestCommand.RunAsync(_folder, includeSuggested: false, TimeSpan.FromSeconds(30), output, error, CancellationToken.None);
        return (exit, output.ToString(), error.ToString());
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
