using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class RuleReviewTests
{
    private static MappingRule Rule(string id, RuleStatus status, double? confidence, params MappingRule[] children) =>
        new(id, id, RuleNode.Element, status, RuleOrigin.Ai, new PathExpr("x"), Children: children.Length > 0 ? children : null,
            Confidence: confidence, Rationale: "why");

    private static MappingDefinition Definition(params MappingRule[] rules) => new(
        MappingDefinition.CurrentFormatVersion, "m", "M",
        new DocumentSpec("A", new Dictionary<string, string>(), null, []), new DocumentSpec("B", new Dictionary<string, string>(), null, []),
        new OutputOptions(), rules, [], [], new UnmappedPaths([], []), []);

    private static MappingRule Find(MappingDefinition definition, string id) => RuleIds.All(definition.Rules).Single(r => r.Id == id);

    [Test]
    public void TestSetStatus_WhenTheRuleIsNested_ChangesOnlyThatRuleAndKeepsItsOriginConfidenceAndRationale()
    {
        // Arrange
        var definition = Definition(Rule("root", RuleStatus.Approved, null, Rule("a", RuleStatus.Suggested, 0.7), Rule("b", RuleStatus.Suggested, 0.7)));

        // Act
        var result = RuleReview.SetStatus(definition, "a", RuleStatus.Approved);

        // Assert
        Assert.That(result.Succeeded, Is.True);
        var a = Find(result.Definition, "a");
        Assert.That((a.Status, a.Origin, a.Confidence, a.Rationale), Is.EqualTo((RuleStatus.Approved, RuleOrigin.Ai, (double?)0.7, (string?)"why")));
        Assert.That(Find(result.Definition, "b").Status, Is.EqualTo(RuleStatus.Suggested));
    }

    [Test]
    public void TestSetStatus_WhenTheRuleDoesNotExist_ReturnsTheSameDefinitionAndZS2057()
    {
        // Arrange
        var definition = Definition(Rule("a", RuleStatus.Suggested, 0.7));

        // Act
        var result = RuleReview.SetStatus(definition, "nope", RuleStatus.Approved);

        // Assert
        Assert.That(result.Succeeded, Is.False);
        Assert.That(result.Definition, Is.SameAs(definition));
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2057"));
    }

    [TestCase(0.9, true)]
    [TestCase(0.95, true)]
    [TestCase(0.89, false)]
    public void TestApproveAtLeast_WhenConfidenceIsAtOrBelowTheThreshold_ApprovesOnlyFromTheThreshold(double confidence, bool approved)
    {
        // Arrange
        var definition = Definition(Rule("a", RuleStatus.Suggested, confidence));

        // Act
        var (result, count) = RuleReview.ApproveAtLeast(definition, 0.9);

        // Assert
        Assert.That(count, Is.EqualTo(approved ? 1 : 0));
        Assert.That(Find(result, "a").Status, Is.EqualTo(approved ? RuleStatus.Approved : RuleStatus.Suggested));
    }

    [Test]
    public void TestApproveAtLeast_WhenRulesAreRejectedApprovedOrWithoutConfidence_LeavesThemAlone()
    {
        // Arrange
        var definition = Definition(
            Rule("rejected", RuleStatus.Rejected, 0.99),
            Rule("none", RuleStatus.Suggested, null),
            Rule("parent", RuleStatus.Suggested, 0.95, Rule("child", RuleStatus.Suggested, 0.92)));

        // Act
        var (result, count) = RuleReview.ApproveAtLeast(definition, 0.9);

        // Assert
        Assert.That(count, Is.EqualTo(2));
        Assert.That(new[] { "rejected", "none", "parent", "child" }.Select(id => Find(result, id).Status),
            Is.EqualTo(new[] { RuleStatus.Rejected, RuleStatus.Suggested, RuleStatus.Approved, RuleStatus.Approved }));
        Assert.That(RuleReview.ApprovableAtLeast(definition, 0.9).Select(r => r.Id), Is.EqualTo(new[] { "parent", "child" }));
    }
}
