using ZoatStudio.AI;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Core.Schema;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Projects;
using ZoatStudio.Schema;

namespace ZoatStudio.Integration.Tests.Scenarios;

[TestFixture]
public class ProjectCreationTests
{
    private string _root = "";

    private static ProjectStore Store() => new(new MappingSerializer(new JsonSchemaNetValidator()));

    [SetUp]
    public void SetUp()
    {
        _root = Path.Combine(Path.GetTempPath(), "zoat-create-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_root, true);

    [Test]
    public async Task TestCreateAsync_WhenFolderIsNew_WritesTheLayoutManifestAndGitignore()
    {
        // Arrange
        var folder = Path.Combine(_root, "customer");

        // Act
        var result = await Store().CreateAsync(folder, "Customer integration", CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(File.Exists(Path.Combine(folder, "CustomerIntegration.zoatstudio.json")), Is.True);
        foreach (var sub in new[] { "schemas", "samples/source", "samples/target", "mappings", "tests" })
        {
            Assert.That(Directory.Exists(Path.Combine(folder, sub)), Is.True, sub);
        }
        Assert.That(File.ReadAllText(Path.Combine(folder, ".gitignore")), Is.EqualTo("generated/\n.zoatstudio/\n"));
    }

    [Test]
    public async Task TestCreateAsync_WhenCreatedThenOpened_RoundTripsAndKeepsTheManifestStable()
    {
        // Arrange
        var folder = Path.Combine(_root, "p");
        await Store().CreateAsync(folder, "Customer integration", CancellationToken.None);
        var manifest = Path.Combine(folder, "CustomerIntegration.zoatstudio.json");
        var before = await File.ReadAllTextAsync(manifest);

        // Act
        var opened = await Store().OpenAsync(folder, CancellationToken.None);
        await Store().SaveAsync(opened.Project!, CancellationToken.None);

        // Assert
        Assert.That(opened.Succeeded, Is.True);
        Assert.That(opened.Project!.Manifest.Name, Is.EqualTo("Customer integration"));
        Assert.That(opened.Project.Manifest.Ai.ShareSampleValues, Is.True);
        Assert.That(await File.ReadAllTextAsync(manifest), Is.EqualTo(before));
    }

    [Test]
    public async Task TestCreateAsync_WhenFolderAlreadyHoldsAProject_RefusesWithZS2046AndChangesNothing()
    {
        // Arrange
        var folder = Path.Combine(_root, "p");
        await Store().CreateAsync(folder, "First", CancellationToken.None);
        var before = await File.ReadAllTextAsync(Path.Combine(folder, "First.zoatstudio.json"));

        // Act
        var second = await Store().CreateAsync(folder, "Second", CancellationToken.None);

        // Assert
        Assert.That(second.Project, Is.Null);
        Assert.That(second.Diagnostics.Single().Code, Is.EqualTo("ZS2046"));
        Assert.That(File.Exists(Path.Combine(folder, "Second.zoatstudio.json")), Is.False);
        Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "First.zoatstudio.json")), Is.EqualTo(before));
    }

    [TestCase("")]
    [TestCase("   ")]
    [TestCase("!!!")]
    public async Task TestCreateAsync_WhenNameHasNoLettersOrDigits_RefusesWithZS2047(string name)
    {
        // Arrange / Act
        var result = await Store().CreateAsync(Path.Combine(_root, "p"), name, CancellationToken.None);

        // Assert
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2047"));
        Assert.That(Directory.Exists(Path.Combine(_root, "p")), Is.False);
    }

    [Test]
    public async Task TestCreateAsync_WhenFolderExistsWithOtherFiles_KeepsThemAndDoesNotTouchAnExistingGitignore()
    {
        // Arrange
        var folder = Path.Combine(_root, "existing");
        Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(Path.Combine(folder, ".gitignore"), "bin/\n");
        await File.WriteAllTextAsync(Path.Combine(folder, "notes.txt"), "keep");

        // Act
        var result = await Store().CreateAsync(folder, "P", CancellationToken.None);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, ".gitignore")), Is.EqualTo("bin/\n"));
        Assert.That(await File.ReadAllTextAsync(Path.Combine(folder, "notes.txt")), Is.EqualTo("keep"));
    }

    [TestCase(ProjectFileKind.Schema, "customer.xsd", "schemas/customer.xsd")]
    [TestCase(ProjectFileKind.SourceSample, "c1.xml", "samples/source/c1.xml")]
    [TestCase(ProjectFileKind.TargetSample, "p.XML", "samples/target/p.XML")]
    public async Task TestAddFileAsync_WhenNameAndExtensionMatch_WritesIntoTheRightFolder(ProjectFileKind kind, string name, string expected)
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;

        // Act
        var (relative, problem) = await Store().AddFileAsync(project, kind, name, "<a/>", false, CancellationToken.None);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(relative, Is.EqualTo(expected));
        Assert.That(File.ReadAllText(Path.Combine(project.Folder, expected)), Is.EqualTo("<a/>"));
    }

    [TestCase("../../evil.xsd")]
    [TestCase("..\\evil.xsd")]
    [TestCase("a/b/c.xsd")]
    public async Task TestAddFileAsync_WhenNameHasAPath_KeepsOnlyTheFileNameInsideTheProject(string name)
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;

        // Act
        var (relative, problem) = await Store().AddFileAsync(project, ProjectFileKind.Schema, name, "<a/>", false, CancellationToken.None);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(relative, Does.StartWith("schemas/").And.Not.Contain(".."));
        Assert.That(File.Exists(Path.Combine(_root, "evil.xsd")), Is.False);
        Assert.That(Directory.GetFiles(project.Folder, "*.xsd", SearchOption.AllDirectories), Has.Length.EqualTo(1));
    }

    [TestCase("notes.txt", ProjectFileKind.Schema)]
    [TestCase("a.xml", ProjectFileKind.Schema)]
    [TestCase("a.xsd", ProjectFileKind.SourceSample)]
    [TestCase(".hidden.xml", ProjectFileKind.SourceSample)]
    [TestCase("", ProjectFileKind.Schema)]
    public async Task TestAddFileAsync_WhenFileIsNotAcceptable_ReportsZS2048(string name, ProjectFileKind kind)
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;

        // Act
        var (relative, problem) = await Store().AddFileAsync(project, kind, name, "<a/>", false, CancellationToken.None);

        // Assert
        Assert.That(relative, Is.Null);
        Assert.That(problem!.Code, Is.EqualTo("ZS2048"));
    }

    [Test]
    public async Task TestAddFileAsync_WhenFileExists_RefusesUnlessOverwriteIsSet()
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        await Store().AddFileAsync(project, ProjectFileKind.Schema, "a.xsd", "<one/>", false, CancellationToken.None);

        // Act
        var refused = await Store().AddFileAsync(project, ProjectFileKind.Schema, "a.xsd", "<two/>", false, CancellationToken.None);
        var replaced = await Store().AddFileAsync(project, ProjectFileKind.Schema, "a.xsd", "<two/>", true, CancellationToken.None);

        // Assert
        Assert.That(refused.Problem!.Code, Is.EqualTo("ZS2049"));
        Assert.That(replaced.Problem, Is.Null);
        Assert.That(File.ReadAllText(Path.Combine(project.Folder, "schemas", "a.xsd")), Is.EqualTo("<two/>"));
    }

    [Test]
    public async Task TestNewMapping_WhenAddedAndSaved_StartsWithARootContainerThatHasNoErrors()
    {
        // Arrange
        var store = Store();
        var project = (await store.CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var scenario = Fixtures.Path("scenarios", "nested-restructure");
        await store.AddFileAsync(project, ProjectFileKind.Schema, "customer.xsd", File.ReadAllText(Path.Combine(scenario, "source.xsd")), false, CancellationToken.None);
        await store.AddFileAsync(project, ProjectFileKind.Schema, "person.xsd", File.ReadAllText(Path.Combine(scenario, "target.xsd")), false, CancellationToken.None);
        var definition = ProjectEditor.NewMapping("customer-to-person", "Customer to Person",
            new DocumentSpec("Customer", new Dictionary<string, string>(), "schemas/customer.xsd", []),
            new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));

        // Act
        var (added, problem) = ProjectEditor.AddMapping(project, definition);
        await store.SaveAsync(added!, CancellationToken.None);
        var reopened = await store.OpenAsync(project.Folder, CancellationToken.None);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(reopened.Succeeded, Is.True, string.Join("; ", reopened.Diagnostics.Select(d => d.Message)));
        var mapping = reopened.Project!.Mappings.Single();
        Assert.That(mapping.RelativePath, Is.EqualTo("mappings/customer-to-person.mapping.json"));
        var root = mapping.Definition.Rules.Single();
        Assert.That((root.Id, root.Target, root.Node, root.Context), Is.EqualTo(("r-root", "Person", RuleNode.Container, "/Customer")));
        var run = ZoatStudio.Pipeline.ProjectPipeline.Generate(reopened.Project, mapping, false);
        Assert.That(run.Diagnostics.Where(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error), Is.Empty,
            string.Join("; ", run.Diagnostics.Select(d => d.Code + " " + d.Message)));
    }

    [Test]
    public async Task TestSaveAsync_WhenAMappingIsNotSchemaValid_RefusesAndLeavesEveryFileUnchanged()
    {
        // Arrange
        var store = Store();
        var project = (await store.CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var spec = new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);
        project = ProjectEditor.AddMapping(project, ProjectEditor.NewMapping("m1", "M", spec, spec)).Project!;
        await store.SaveAsync(project, CancellationToken.None);
        var files = Directory.GetFiles(project.Folder, "*", SearchOption.AllDirectories);
        var before = files.ToDictionary(f => f, File.ReadAllText);
        var broken = ProjectEditor.WithDefinition(project, "m1", project.Mappings.Single().Definition with
        {
            Rules = [new MappingRule("r", "B", RuleNode.Element, Value: new PathExpr(""))],   // an empty path is not allowed by the schema
        });

        // Act
        var violations = store.CheckBeforeSave(broken);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => store.SaveAsync(broken, CancellationToken.None));

        // Assert
        Assert.That(violations, Is.Not.Empty);
        Assert.That(violations.First().Location?.File, Is.EqualTo("mappings/m1.mapping.json"));
        Assert.That(error!.Message, Does.StartWith("Not saved"));
        Assert.That(Directory.GetFiles(project.Folder, "*", SearchOption.AllDirectories).ToDictionary(f => f, File.ReadAllText), Is.EqualTo(before));
    }

    [Test]
    public async Task TestSaveAsync_WhenAMappingIsOnlySemanticallyWrong_StillSavesAndReopens()
    {
        // Arrange: the source path does not exist, which the mapping validator reports but the schema allows.
        var store = Store();
        var project = (await store.CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var spec = new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);
        project = ProjectEditor.AddMapping(project, ProjectEditor.NewMapping("m1", "M", spec, spec)).Project!;
        project = ProjectEditor.WithDefinition(project, "m1", project.Mappings.Single().Definition with
        {
            Rules = [new MappingRule("r", "B", RuleNode.Element, Value: new PathExpr("does/not/exist"))],
        });

        // Act
        await store.SaveAsync(project, CancellationToken.None);
        var reopened = await store.OpenAsync(project.Folder, CancellationToken.None);

        // Assert
        Assert.That(reopened.Succeeded, Is.True);
        Assert.That(reopened.Project!.Mappings.Single().Definition.Rules.Single().Value, Is.EqualTo(new PathExpr("does/not/exist")));
    }

    [TestCase("1bad")]
    [TestCase("has space")]
    [TestCase("")]
    public async Task TestAddMapping_WhenIdIsNotAValidName_ReportsZS2050(string id)
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var definition = ProjectEditor.NewMapping(id, "x", new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]), new DocumentSpec("B", new Dictionary<string, string>(), null, ["samples/source/x.xml"]));

        // Act
        var (added, problem) = ProjectEditor.AddMapping(project, definition);

        // Assert
        Assert.That(added, Is.Null);
        Assert.That(problem!.Code, Is.EqualTo("ZS2050"));
    }

    [TestCase("", "B")]
    [TestCase("A", " ")]
    public async Task TestAddMapping_WhenARootIsMissing_ReportsZS2058(string sourceRoot, string targetRoot)
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var definition = ProjectEditor.NewMapping("m", "M", new DocumentSpec(sourceRoot, new Dictionary<string, string>(), null, ["samples/source/x.xml"]), new DocumentSpec(targetRoot, new Dictionary<string, string>(), null, ["samples/source/x.xml"]));

        // Act
        var (added, problem) = ProjectEditor.AddMapping(project, definition);

        // Assert
        Assert.That(added, Is.Null);
        Assert.That(problem!.Code, Is.EqualTo("ZS2058"));
    }

    [Test]
    public async Task TestAddMapping_WhenIdIsAlreadyUsed_ReportsZS2050()
    {
        // Arrange
        var project = (await Store().CreateAsync(Path.Combine(_root, "p"), "P", CancellationToken.None)).Project!;
        var spec = new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);
        var (first, _) = ProjectEditor.AddMapping(project, ProjectEditor.NewMapping("m", "M", spec, spec));

        // Act
        var (second, problem) = ProjectEditor.AddMapping(first!, ProjectEditor.NewMapping("m", "Other", spec, spec));

        // Assert
        Assert.That(second, Is.Null);
        Assert.That(problem!.Message, Does.Contain("already has"));
    }
}

[TestFixture]
public class RecentProjectsTests
{
    private string _file = "";

    [SetUp]
    public void SetUp() => _file = Path.Combine(Path.GetTempPath(), "zoat-recent-" + Guid.NewGuid().ToString("N") + ".json");

    [TearDown]
    public void TearDown()
    {
        if (File.Exists(_file))
        {
            File.Delete(_file);
        }
    }

    [Test]
    public void TestAdd_WhenCalledSeveralTimes_KeepsNewestFirstWithoutDuplicates()
    {
        // Arrange
        var recent = new RecentProjects(_file);

        // Act
        recent.Add("/tmp/a");
        recent.Add("/tmp/b");
        recent.Add("/tmp/a");

        // Assert
        Assert.That(recent.Get(), Is.EqualTo(new[] { Path.GetFullPath("/tmp/a"), Path.GetFullPath("/tmp/b") }));
    }

    [Test]
    public void TestAdd_WhenMoreThanTheLimit_DropsTheOldest()
    {
        // Arrange
        var recent = new RecentProjects(_file);

        // Act
        for (var i = 0; i < RecentProjects.Limit + 3; i++)
        {
            recent.Add("/tmp/p" + i);
        }

        // Assert
        Assert.That(recent.Get(), Has.Count.EqualTo(RecentProjects.Limit));
        Assert.That(recent.Get()[0], Does.EndWith("p" + (RecentProjects.Limit + 2)));
    }

    [Test]
    public void TestAdd_WhenFileHasAnAiSectionAndAnUnknownOne_KeepsBothAndAiSettingsStillLoad()
    {
        // Arrange
        File.WriteAllText(_file, """
            { "ai": { "defaultProfile": "work", "profiles": { "work": { "provider": "openai", "model": "gpt-x", "apiKeyVariable": "K" } } },
              "future": { "x": [1, 2] } }
            """);

        // Act
        new RecentProjects(_file).Add("/tmp/a");
        var (ai, problem) = AiAppSettings.Load(_file);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(ai.Resolve("default")!.Model, Is.EqualTo("gpt-x"));
        var text = File.ReadAllText(_file);
        Assert.That(text, Does.Contain("\"future\"").And.Contain("\"recentProjects\"").And.Contain("\"apiKeyVariable\": \"K\""));
        Assert.That(Directory.GetFiles(Path.GetDirectoryName(_file)!, Path.GetFileName(_file) + "*.tmp"), Is.Empty);
    }

    [Test]
    public void TestGet_WhenFileIsDamaged_ReturnsNothingInsteadOfThrowing()
    {
        // Arrange
        File.WriteAllText(_file, "{ not json");

        // Act
        var recent = new RecentProjects(_file);

        // Assert
        Assert.That(recent.Get(), Is.Empty);
        Assert.DoesNotThrow(() => recent.Add("/tmp/a"));
        Assert.That(File.ReadAllText(_file), Is.EqualTo("{ not json"));
    }
}
