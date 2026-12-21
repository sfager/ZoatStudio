using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Core.Schema;
using ZoatStudio.Engines;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>
/// The M4 done-when without any UI: Customer to Person built from an empty mapping by editor operations only (no JSON edited),
/// saved, reopened, generated and run against the project's test case.
/// </summary>
[TestFixture]
public class BuildFromEmptyTests
{
    private string _folder = "";
    private ProjectStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-build-" + Guid.NewGuid().ToString("N"));
        _store = new ProjectStore(new MappingSerializer(new JsonSchemaNetValidator()));
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private static string Fixture(params string[] parts) => Fixtures.Path(["projects", "customer-integration", .. parts]);

    private static SchemaNode Find(SchemaModel model, string path)
    {
        IEnumerable<SchemaNode> Walk(SchemaNode node) => new[] { node }.Concat(node.Children.SelectMany(Walk));
        return Walk(model.Root).First(n => n.Path == path);
    }

    private async Task<(ZoatStudioProject Project, SchemaModel Source, SchemaModel Target)> NewProject()
    {
        var project = (await _store.CreateAsync(_folder, "Customer integration", CancellationToken.None)).Project!;
        await _store.AddFileAsync(project, ProjectFileKind.Schema, "customer.xsd", File.ReadAllText(Fixture("schemas", "customer.xsd")), false, CancellationToken.None);
        await _store.AddFileAsync(project, ProjectFileKind.Schema, "person.xsd", File.ReadAllText(Fixture("schemas", "person.xsd")), false, CancellationToken.None);
        Directory.CreateDirectory(Path.Combine(_folder, "tests", "customer-to-person"));
        foreach (var file in Directory.GetFiles(Fixture("tests", "customer-to-person")))
        {
            File.Copy(file, Path.Combine(_folder, "tests", "customer-to-person", Path.GetFileName(file)));
        }

        var definition = ProjectEditor.NewMapping("customer-to-person", "Customer to Person",
            new DocumentSpec("Customer", new Dictionary<string, string>(), "schemas/customer.xsd", []),
            new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));
        project = ProjectEditor.AddMapping(project, definition).Project!;
        var diagnostics = new List<Diagnostic>();
        var source = ProjectPipeline.AnalyzeDocument(project, definition.Source, "source", diagnostics)!;
        var target = ProjectPipeline.AnalyzeDocument(project, definition.Target, "target", diagnostics)!;
        Assert.That(diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty);
        return (project, source, target);
    }

    private static MappingDefinition Apply(EditResult result)
    {
        Assert.That(result.Succeeded, Is.True, result.Problem?.Message);
        return result.Definition;
    }

    /// <summary>The three approved rules of the fixture: FullName, Location, StreetAddress.</summary>
    private static MappingDefinition BuildApprovedRules(MappingEditor editor, MappingDefinition definition, SchemaModel source, SchemaModel target)
    {
        definition = Apply(editor.MapNode(definition, Find(source, "/Customer/FirstName"), Find(target, "/Person/FullName")));
        definition = Apply(editor.SetValue(definition, "r-person-fullname", new ConcatExpr([new PathExpr("FirstName"), new PathExpr("LastName")], " ")));
        definition = Apply(editor.MapNode(definition, Find(source, "/Customer/Address"), Find(target, "/Person/Location")));
        definition = Apply(editor.UpdateRule(definition, "r-person-location", r => r with { EmitWhen = "Address" }));
        return Apply(editor.MapNode(definition, Find(source, "/Customer/Address/Street"), Find(target, "/Person/Location/StreetAddress")));
    }

    private async Task<MappingTestRun> SaveReopenAndRun(ZoatStudioProject project, MappingDefinition definition)
    {
        project = ProjectEditor.WithDefinition(project, "customer-to-person", definition);
        await _store.SaveAsync(project, CancellationToken.None);
        var reopened = await _store.OpenAsync(_folder, CancellationToken.None);
        Assert.That(reopened.Succeeded, Is.True, string.Join("; ", reopened.Diagnostics.Select(d => d.Message)));
        Assert.That(reopened.Project!.Mappings.Single().Definition, Is.EqualTo(definition).Using<MappingDefinition>((a, b) =>
            new MappingSerializer(new JsonSchemaNetValidator()).Serialize(a) == new MappingSerializer(new JsonSchemaNetValidator()).Serialize(b)));
        return await ProjectPipeline.TestMappingAsync(reopened.Project, reopened.Project.Mappings.Single(), false, TimeSpan.FromSeconds(30), EngineRegistry.CreateDefault(), CancellationToken.None);
    }

    [Test]
    public async Task TestBuildFromEmpty_WhenTheApprovedRulesAreMadeWithEditorOperations_PassesTheProjectTestCase()
    {
        // Arrange
        var (project, source, target) = await NewProject();
        var editor = new MappingEditor(source, target);

        // Act
        var definition = BuildApprovedRules(editor, project.Mappings.Single().Definition, source, target);
        var run = await SaveReopenAndRun(project, definition);

        // Assert
        Assert.That(run.Run.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty, string.Join("; ", run.Run.Diagnostics.Select(d => d.Code + " " + d.Message)));
        Assert.That(run.Result!.Cases.Select(c => (c.Name, c.Passed)), Is.EqualTo(new[] { ("case-01", true) }),
            string.Join("; ", run.Result.Cases.SelectMany(c => c.Diagnostics).Select(d => d.Message)));
    }

    [Test]
    public async Task TestBuildFromEmpty_WhenCityNameIsAlsoMapped_TheOutputGainsCityNameInSchemaOrder()
    {
        // Arrange: the fixture keeps r-city as only suggested, so its expected output has no CityName. A rule built by hand is approved,
        // so the output has it. The fixture's expected file is not changed; this test checks the output in a copy.
        var (project, source, target) = await NewProject();
        var editor = new MappingEditor(source, target);
        var definition = BuildApprovedRules(editor, project.Mappings.Single().Definition, source, target);
        definition = Apply(editor.MapNode(definition, Find(source, "/Customer/Address/City"), Find(target, "/Person/Location/CityName")));
        var expected = File.ReadAllText(Path.Combine(_folder, "tests", "customer-to-person", "case-01.expected.xml"))
            .Replace("</StreetAddress>", "</StreetAddress>\n    <CityName>Greenville</CityName>");
        File.WriteAllText(Path.Combine(_folder, "tests", "customer-to-person", "case-01.expected.xml"), expected);

        // Act
        var run = await SaveReopenAndRun(project, definition);

        // Assert
        Assert.That(run.Result!.Cases.Single().Passed, Is.True, string.Join("; ", run.Result.Cases.SelectMany(c => c.Diagnostics).Select(d => d.Message)));
    }

    [Test]
    public async Task TestBuildFromEmpty_WhenCompared_ApprovedRulesHaveTheSameShapeAsTheFixtureMapping()
    {
        // Arrange
        var (project, source, target) = await NewProject();

        // Act
        var definition = BuildApprovedRules(new MappingEditor(source, target), project.Mappings.Single().Definition, source, target);

        // Assert
        var fixture = (await _store.OpenAsync(Fixture(), CancellationToken.None)).Project!.Mappings.Single().Definition;
        static IEnumerable<string> Shape(IEnumerable<MappingRule> rules) => RuleIds.All(rules)
            .Where(r => r.Status == RuleStatus.Approved).Select(r => $"{r.Target}|{r.Node}|{r.Context}|{r.EmitWhen}|{ValueExprs.Summary(r.Value)}");
        Assert.That(Shape(definition.Rules), Is.EqualTo(Shape(fixture.Rules)));
    }
}
