using ZoatStudio.Core.Projects;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Projects;

namespace ZoatStudio.Integration.Tests.Scenarios;

[TestFixture]
public class ProjectStoreTests
{
    private string _folder = "";

    private static ProjectStore Store() => new(new MappingSerializer(new JsonSchemaNetValidator()));

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-store-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixtures.Path("projects", "customer-integration"), _folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    [Test]
    public async Task TestOpenAsync_WhenGivenTheFolderOrTheManifest_LoadsTheSameProject()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");

        // Act
        var byFolder = await Store().OpenAsync(_folder, CancellationToken.None);
        var byFile = await Store().OpenAsync(manifest, CancellationToken.None);

        // Assert
        Assert.That(byFolder.Succeeded, Is.True, string.Join("; ", byFolder.Diagnostics.Select(d => d.Message)));
        Assert.That(byFile.Succeeded, Is.True);
        Assert.That(byFolder.Project!.Manifest.Name, Is.EqualTo("Customer integration"));
        Assert.That(byFolder.Project.Mappings.Single().Definition.Id, Is.EqualTo("customer-to-person"));
        Assert.That(byFile.Project!.ManifestFile, Is.EqualTo(byFolder.Project.ManifestFile));
    }

    [Test]
    public async Task TestSaveAsync_WhenProjectIsOpenedAndSaved_KeepsFilesByteIdentical()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");
        var mapping = Path.Combine(_folder, "mappings", "customer-to-person.mapping.json");
        var before = (await File.ReadAllTextAsync(manifest), await File.ReadAllTextAsync(mapping));
        var opened = await Store().OpenAsync(_folder, CancellationToken.None);

        // Act
        await Store().SaveAsync(opened.Project!, CancellationToken.None);

        // Assert
        Assert.That(await File.ReadAllTextAsync(manifest), Is.EqualTo(before.Item1));
        Assert.That(await File.ReadAllTextAsync(mapping), Is.EqualTo(before.Item2));
        Assert.That(Directory.GetFiles(_folder, "*.tmp", SearchOption.AllDirectories), Is.Empty);
    }

    [Test]
    public async Task TestSaveAsync_WhenAMappingChanges_ReopensWithTheChange()
    {
        // Arrange
        var opened = await Store().OpenAsync(_folder, CancellationToken.None);
        var project = opened.Project!;
        var renamed = project.Mappings[0] with { Definition = project.Mappings[0].Definition with { Name = "Renamed" } };

        // Act
        await Store().SaveAsync(project with { Mappings = [renamed] }, CancellationToken.None);
        var reopened = await Store().OpenAsync(_folder, CancellationToken.None);

        // Assert
        Assert.That(reopened.Project!.Mappings.Single().Definition.Name, Is.EqualTo("Renamed"));
    }

    [Test]
    public async Task TestOpenAsync_WhenManifestVersionIsUnknown_ReportsZS2043()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest)).Replace("\"formatVersion\": \"1.0\"", "\"formatVersion\": \"9.0\""));

        // Act
        var result = await Store().OpenAsync(_folder, CancellationToken.None);

        // Assert
        Assert.That(result.Project, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2043"));
    }

    [Test]
    public async Task TestOpenAsync_WhenManifestHasUnknownMember_ReportsZS2042()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest)).Replace("\"name\"", "\"nmae\": 1, \"name\""));

        // Act
        var result = await Store().OpenAsync(_folder, CancellationToken.None);

        // Assert
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2042"));
    }

    [Test]
    public async Task TestOpenAsync_WhenTwoManifestsExist_ReportsZS2041()
    {
        // Arrange
        File.Copy(Path.Combine(_folder, "CustomerIntegration.zoatstudio.json"), Path.Combine(_folder, "Other.zoatstudio.json"));

        // Act
        var result = await Store().OpenAsync(_folder, CancellationToken.None);

        // Assert
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2041"));
    }

    [Test]
    public async Task TestOpenAsync_WhenMappingFileIsMissing_ReportsZS2045()
    {
        // Arrange
        File.Delete(Path.Combine(_folder, "mappings", "customer-to-person.mapping.json"));

        // Act
        var result = await Store().OpenAsync(_folder, CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2045"));
    }

    [Test]
    public async Task TestFindTestCases_WhenFolderHasCases_ReturnsThemInNameOrderWithOptionalFiles()
    {
        // Arrange
        var folder = Path.Combine(_folder, "tests", "customer-to-person");
        File.WriteAllText(Path.Combine(folder, "case-02.input.xml"), "<Customer/>");
        File.WriteAllText(Path.Combine(folder, "case-02.parameters.json"), "{}");
        var opened = await Store().OpenAsync(_folder, CancellationToken.None);

        // Act
        var cases = ProjectStore.FindTestCases(opened.Project!, "customer-to-person");

        // Assert
        Assert.That(cases.Select(c => c.Name), Is.EqualTo(new[] { "case-01", "case-02" }));
        Assert.That(cases[0].ExpectedPath, Is.Not.Null);
        Assert.That(cases[0].ParametersPath, Is.Null);
        Assert.That(cases[1].ExpectedPath, Is.Null);
        Assert.That(cases[1].ParametersPath, Is.Not.Null);
    }

    [Test]
    public async Task TestFindTestCases_WhenNoFolderForTheMapping_ReturnsNothing()
    {
        // Arrange
        var opened = await Store().OpenAsync(_folder, CancellationToken.None);

        // Act
        var cases = ProjectStore.FindTestCases(opened.Project!, "unknown-mapping");

        // Assert
        Assert.That(cases, Is.Empty);
    }

    [TestCase("mappings/a.json", true)]
    [TestCase("../x.json", false)]
    [TestCase("a/../../x.json", false)]
    [TestCase("/etc/passwd", false)]
    public void TestTryResolve_WhenPathChecked_OnlyAcceptsPathsInsideTheFolder(string relative, bool inside)
    {
        // Arrange
        var folder = Path.Combine(Path.GetTempPath(), "zoat-resolve");

        // Act
        var accepted = ProjectPaths.TryResolve(folder, relative, out _);

        // Assert
        Assert.That(accepted, Is.EqualTo(inside));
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
