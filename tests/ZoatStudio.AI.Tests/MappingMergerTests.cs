using System.Text.Json;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.AI.Tests;

[TestFixture]
public class MappingMergerTests
{
    private readonly AnalyzerHarness _h = new();

    private static MappingRule Leaf(string id, string target, string path, RuleStatus status = RuleStatus.Approved, RuleOrigin origin = RuleOrigin.User) =>
        new(id, target, RuleNode.Element, status, origin, Value: new PathExpr(path));

    private static MappingRule Container(string id, string target, string context, params MappingRule[] children) =>
        new(id, target, RuleNode.Container, Context: context, Children: children);

    private MappingDefinition With(params MappingRule[] rules) => _h.Empty with { Rules = rules };

    private static string Bytes(MappingRule rule) => JsonSerializer.Serialize(rule, MappingJson.Options);

    private async Task<MappingDefinition> RunAsync(MappingDefinition existing, string reply = "customer-to-person.valid.json")
    {
        var analysis = await _h.Analyzer(FakeChatClient.FromFixtures(reply)).AnalyzeAsync(_h.Source, _h.Target, _h.Options(existing), CancellationToken.None);
        Assert.That(analysis.Definition, Is.Not.Null, string.Join("; ", analysis.Diagnostics.Select(d => d.Message)));
        return analysis.Definition!;
    }

    [Test]
    public async Task TestMerge_WhenApprovedRulesExist_KeepsThemByteIdenticalAndProposesOnlyTheRest()
    {
        // Arrange
        var approved = Leaf("r-name", "FullName", "FirstName");
        var existing = With(Container("r-person", "Person", "/Customer", approved));

        // Act
        var merged = await RunAsync(existing);

        // Assert
        var rules = AnalyzerHarness.All(merged.Rules).ToList();
        Assert.That(rules.Count(r => r.Target == "FullName"), Is.EqualTo(1));
        Assert.That(Bytes(AnalyzerHarness.Find(merged, "FullName")), Is.EqualTo(Bytes(approved)));
        Assert.That(merged.Rules.Single().Id, Is.EqualTo("r-person"));
        Assert.That(merged.Rules.Single().Status, Is.EqualTo(RuleStatus.Approved));
        Assert.That(merged.Rules.Single().Children!.Select(r => r.Target), Is.EqualTo(new[] { "FullName", "Location" }));
        Assert.That(AnalyzerHarness.Find(merged, "Location").Status, Is.EqualTo(RuleStatus.Suggested));
        Assert.That(AnalyzerHarness.Find(merged, "StreetAddress").Id, Is.EqualTo("ai-person-location-streetaddress"));
    }

    [Test]
    public async Task TestMerge_WhenAnApprovedLeafCoversATarget_TheProposalForItIsDropped()
    {
        // Arrange
        var street = Leaf("r-street", "StreetAddress", "Street");
        var existing = With(Container("r-person", "Person", "/Customer", Container("r-loc", "Location", "Address", street)));

        // Act
        var merged = await RunAsync(existing);

        // Assert
        Assert.That(Bytes(AnalyzerHarness.Find(merged, "StreetAddress")), Is.EqualTo(Bytes(street)));
        Assert.That(AnalyzerHarness.All(merged.Rules).Count(r => r.Target == "StreetAddress"), Is.EqualTo(1));
        Assert.That(AnalyzerHarness.Find(merged, "Location").Id, Is.EqualTo("r-loc"));
        Assert.That(AnalyzerHarness.Find(merged, "CityName").Status, Is.EqualTo(RuleStatus.Suggested));
    }

    [Test]
    public async Task TestMerge_WhenARuleWasRejected_ItStaysRejectedAndIsNotProposedAgain()
    {
        // Arrange
        var rejected = Leaf("r-city", "CityName", "City", RuleStatus.Rejected);
        var existing = With(Container("r-person", "Person", "/Customer", Container("r-loc", "Location", "Address", rejected)));
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(existing), CancellationToken.None);

        // Assert
        var merged = analysis.Definition!;
        Assert.That(Bytes(AnalyzerHarness.Find(merged, "CityName")), Is.EqualTo(Bytes(rejected)));
        Assert.That(AnalyzerHarness.All(merged.Rules).Count(r => r.Target == "CityName"), Is.EqualTo(1));
        Assert.That(client.Requests[0].Last().Text, Does.Contain("- /Person/Location/CityName"));
    }

    [Test]
    public async Task TestMerge_WhenApprovedRulesAreInThePrompt_TheyAreSentAsFixedFacts()
    {
        // Arrange
        var existing = With(Container("r-person", "Person", "/Customer", Leaf("r-name", "FullName", "FirstName"),
            Leaf("r-sug", "Location", "Address", RuleStatus.Suggested, RuleOrigin.Ai)));
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(existing), CancellationToken.None);

        // Assert
        var user = client.Requests[0].Last().Text;
        Assert.That(user, Does.Contain("\"id\": \"r-name\"").And.Contain("\"id\": \"r-person\""));
        Assert.That(user, Does.Not.Contain("r-sug"));
    }

    [Test]
    public async Task TestMerge_WhenRunAgainWithTheSameReply_GivesIdenticalBytes()
    {
        // Arrange
        var first = await RunAsync(_h.Empty);

        // Act
        var second = await RunAsync(first);

        // Assert
        Assert.That(_h.Serializer.Serialize(second), Is.EqualTo(_h.Serializer.Serialize(first)));
    }

    [Test]
    public async Task TestMerge_WhenOneSuggestionIsApprovedThenRerun_ItSurvivesUnchangedAndTheRestIsReplaced()
    {
        // Arrange
        var first = await RunAsync(_h.Empty);
        var approvedName = AnalyzerHarness.Find(first, "FullName") with { Status = RuleStatus.Approved };
        var afterReview = first with { Rules = [first.Rules[0] with { Children = [approvedName, .. first.Rules[0].Children!.Skip(1)] }] };

        // Act
        var second = await RunAsync(afterReview, "customer-to-person.unknown-function.json");

        // Assert
        Assert.That(Bytes(AnalyzerHarness.Find(second, "FullName")), Is.EqualTo(Bytes(approvedName)));
        Assert.That(AnalyzerHarness.All(second.Rules).Select(r => r.Target), Does.Not.Contain("CityName"));
        Assert.That(AnalyzerHarness.Find(second, "StreetAddress").Status, Is.EqualTo(RuleStatus.Suggested));
    }

    [Test]
    public async Task TestMerge_WhenNewRulesComeBeforeExistingOnes_PlacesThemInTargetSchemaOrder()
    {
        // Arrange
        var existing = With(Container("r-person", "Person", "/Customer", Container("r-loc", "Location", "Address", Leaf("r-street", "StreetAddress", "Street"))));

        // Act
        var merged = await RunAsync(existing);

        // Assert
        Assert.That(merged.Rules.Single().Children!.Select(r => r.Target), Is.EqualTo(new[] { "FullName", "Location" }));
        Assert.That(AnalyzerHarness.Find(merged, "Location").Children!.Select(r => r.Target), Is.EqualTo(new[] { "StreetAddress", "CityName" }));
        Assert.That(_h.Validator.Validate(merged, _h.Source, _h.Target).Where(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error), Is.Empty);
    }

    [Test]
    public void TestMerge_WhenAnOldSuggestionHasAnOverride_ItIsKept()
    {
        // Arrange
        var suggested = Container("ai-person", "Person", "/Customer") with { Status = RuleStatus.Suggested, Origin = RuleOrigin.Ai };
        var existing = With(suggested) with { Overrides = [new XsltOverride("ai-person", "<xsl:template/>")] };

        // Act
        var merged = MappingMerger.Merge(existing, [], [], [], _h.Target);

        // Assert
        Assert.That(merged.Rules.Single().Id, Is.EqualTo("ai-person"));
        Assert.That(merged.Overrides, Has.Count.EqualTo(1));
    }

    [Test]
    public void TestMerge_WhenAnOldSuggestionHoldsAnApprovedRule_TheContainerIsKept()
    {
        // Arrange
        var shell = Container("ai-person", "Person", "/Customer", Leaf("r-name", "FullName", "FirstName"), Leaf("ai-x", "Location", "Address", RuleStatus.Suggested, RuleOrigin.Ai))
            with { Status = RuleStatus.Suggested, Origin = RuleOrigin.Ai };

        // Act
        var merged = MappingMerger.Merge(With(shell), [], [], [], _h.Target);

        // Assert
        Assert.That(merged.Rules.Single().Children!.Select(r => r.Id), Is.EqualTo(new[] { "r-name" }));
    }

    [Test]
    public void TestMerge_WhenAUserSuggestionExists_ItIsNotRemoved()
    {
        // Arrange
        var mine = Leaf("r-mine", "FullName", "FirstName", RuleStatus.Suggested, RuleOrigin.User);
        var existing = With(Container("r-person", "Person", "/Customer", mine));

        // Act
        var merged = MappingMerger.Merge(existing, [], [], [], _h.Target);

        // Assert
        Assert.That(Bytes(AnalyzerHarness.Find(merged, "FullName")), Is.EqualTo(Bytes(mine)));
    }

    [Test]
    public async Task TestMerge_WhenANewRuleIdCollidesWithAnExistingId_AddsASuffix()
    {
        // Arrange
        var existing = With(Container("r-person", "Person", "/Customer", Leaf("ai-person-fullname", "FullName", "FirstName")) with
        {
            Children = [Leaf("ai-person-location", "FullName", "FirstName")],
        });

        // Act
        var merged = await RunAsync(existing);

        // Assert
        var ids = AnalyzerHarness.All(merged.Rules).Select(r => r.Id).ToList();
        Assert.That(ids, Is.Unique);
        Assert.That(ids, Does.Contain("ai-person-location-2"));
    }

    [Test]
    public async Task TestMerge_WhenUnmappedPathsRepeat_AddsEachOnce()
    {
        // Arrange
        var existing = _h.Empty with { Unmapped = new UnmappedPaths(["/Customer/@id"], ["/Person/Gone"]) };

        // Act
        var merged = await RunAsync(existing);

        // Assert
        Assert.That(merged.Unmapped.Source, Is.EqualTo(new[] { "/Customer/@id", "/Customer/Orders" }));
        Assert.That(merged.Unmapped.Target, Is.EqualTo(new[] { "/Person/Gone" }));
    }
}
