using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Engines;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;
using ZoatStudio.Pipeline;
using ZoatStudio.Projects;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>Approving and rejecting the suggested rule of the Customer to Person fixture changes what is generated, and survives save and reopen.</summary>
[TestFixture]
public class RuleReviewScenarioTests
{
    private string _folder = "";
    private ProjectStore _store = null!;

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-review-" + Guid.NewGuid().ToString("N"));
        _store = new ProjectStore(new MappingSerializer(new JsonSchemaNetValidator()));
        CopyDirectory(Fixtures.Path("projects", "customer-integration"), _folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) { File.Copy(file, Path.Combine(to, Path.GetFileName(file))); }
        foreach (var dir in Directory.GetDirectories(from)) { CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir))); }
    }

    private async Task<ZoatStudioProject> Reopen()
    {
        var opened = await _store.OpenAsync(_folder, CancellationToken.None);
        Assert.That(opened.Succeeded, Is.True, string.Join("; ", opened.Diagnostics.Select(d => d.Message)));
        return opened.Project!;
    }

    private async Task<ZoatStudioProject> ReviewSaveAndReopen(RuleStatus status)
    {
        var project = await Reopen();
        var result = RuleReview.SetStatus(project.Mappings.Single().Definition, "r-city", status);
        Assert.That(result.Succeeded, Is.True);
        await _store.SaveAsync(ProjectEditor.WithDefinition(project, "customer-to-person", result.Definition), CancellationToken.None);
        return await Reopen();
    }

    private static MappingRule City(ZoatStudioProject project) =>
        RuleIds.All(project.Mappings.Single().Definition.Rules).Single(r => r.Id == "r-city");

    [Test]
    public async Task TestApprove_WhenTheSuggestedCityRuleIsApproved_TheOutputGainsCityNameAndTheReviewSurvivesSaveAndReopen()
    {
        // Arrange
        var expectedFile = Path.Combine(_folder, "tests", "customer-to-person", "case-01.expected.xml");
        File.WriteAllText(expectedFile, File.ReadAllText(expectedFile).Replace("</StreetAddress>", "</StreetAddress>\n    <CityName>Greenville</CityName>"));

        // Act
        var project = await ReviewSaveAndReopen(RuleStatus.Approved);
        var run = await ProjectPipeline.TestMappingAsync(project, project.Mappings.Single(), false, TimeSpan.FromSeconds(30), EngineRegistry.CreateDefault(), CancellationToken.None);

        // Assert
        var city = City(project);
        Assert.That((city.Status, city.Origin, city.Confidence), Is.EqualTo((RuleStatus.Approved, RuleOrigin.Ai, (double?)0.88)));
        Assert.That(run.Result!.Cases.Select(c => c.Passed), Is.EqualTo(new[] { true }), string.Join("; ", run.Result.Cases.SelectMany(c => c.Diagnostics).Select(d => d.Message)));
    }

    [Test]
    public async Task TestReject_WhenTheSuggestedCityRuleIsRejected_ItStaysInTheFileAndIsNotGeneratedEvenWhenSuggestionsAreIncluded()
    {
        // Act
        var project = await ReviewSaveAndReopen(RuleStatus.Rejected);
        var generated = ProjectPipeline.Generate(project, project.Mappings.Single(), includeSuggested: true);

        // Assert
        Assert.That(City(project).Status, Is.EqualTo(RuleStatus.Rejected));
        Assert.That(generated.Generation!.Xslt, Does.Not.Contain("CityName"));
    }
}
