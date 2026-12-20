using System.Text.Json.Nodes;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Mapping;
using ZoatStudio.Mapping.JsonSchemaNet;

namespace ZoatStudio.AI.Tests;

[TestFixture]
public class ProposalSchemaTests
{
    private static IEnumerable<TestCaseData> Validators()
    {
        yield return new TestCaseData(new HandWrittenJsonSchemaValidator()).SetArgDisplayNames("handwritten");
        yield return new TestCaseData(new JsonSchemaNetValidator()).SetArgDisplayNames("jsonschemanet");
    }

    private const string Valid = """
        { "rules": [ { "target": "Person", "node": "container", "context": "/Customer", "children": [
            { "target": "FullName", "node": "element", "confidence": 0.9, "rationale": "joins names",
              "value": { "kind": "concat", "separator": " ", "parts": [ { "kind": "path", "path": "First" }, { "kind": "path", "path": "Last" } ] } } ] } ],
          "unmappedSource": [ { "path": "/Customer/@id", "reason": "No identifier in target" } ],
          "unmappedTarget": [ { "path": "/Person/Email" } ],
          "questions": [ "Is LastName always present?" ] }
        """;

    [TestCaseSource(nameof(Validators))]
    public void TestValidate_WhenProposalIsValid_ReturnsNoDiagnostics(IJsonSchemaValidator validator)
    {
        // Arrange
        var instance = JsonNode.Parse(Valid);

        // Act
        var diagnostics = validator.Validate(instance, ProposalSchema.Json, "ZS5001");

        // Assert
        Assert.That(diagnostics, Is.Empty, string.Join("; ", diagnostics.Select(d => d.Message)));
    }

    [TestCaseSource(nameof(Validators))]
    public void TestValidate_WhenModelAlsoSendsIdStatusAndOrigin_StillAccepts(IJsonSchemaValidator validator)
    {
        // Arrange
        var instance = JsonNode.Parse("""{ "rules": [ { "id": "r1", "target": "Person", "node": "container", "status": "approved", "origin": "user", "children": [] } ] }""");

        // Act
        var diagnostics = validator.Validate(instance, ProposalSchema.Json, "ZS5001");

        // Assert
        Assert.That(diagnostics, Is.Empty);
    }

    [TestCaseSource(nameof(Validators))]
    public void TestValidate_WhenProposalIsWrong_ReportsTheSamePointerOnBothValidators(IJsonSchemaValidator validator)
    {
        // Arrange
        var instance = JsonNode.Parse("""{ "rules": [ { "target": "Person", "node": "blob" } ], "questions": [ 3 ] }""");

        // Act
        var pointers = validator.Validate(instance, ProposalSchema.Json, "ZS5001").Select(d => d.Location?.Path).ToList();

        // Assert
        Assert.That(pointers, Does.Contain("/rules/0/node"));
        Assert.That(pointers, Does.Contain("/questions/0"));
    }

    [TestCaseSource(nameof(Validators))]
    public void TestValidate_WhenRulesAreMissingOrAConfidenceIsOutOfRange_Rejects(IJsonSchemaValidator validator)
    {
        // Arrange
        var missing = JsonNode.Parse("""{ "questions": [] }""");
        var outOfRange = JsonNode.Parse("""{ "rules": [ { "target": "A", "node": "element", "confidence": 1.4, "value": { "kind": "const", "value": "x" } } ] }""");

        // Act
        var first = validator.Validate(missing, ProposalSchema.Json, "ZS5001");
        var second = validator.Validate(outOfRange, ProposalSchema.Json, "ZS5001");

        // Assert
        Assert.That(first, Is.Not.Empty);
        Assert.That(second.Select(d => d.Location?.Path), Does.Contain("/rules/0/confidence"));
    }

    [Test]
    public void TestProposalSchema_WhenComparedWithTheMappingSchema_SharesEveryDefinitionExceptTheRuleIdAndFunctionNameList()
    {
        // Arrange
        var mapping = JsonNode.Parse(MappingSchema.Json)!["$defs"]!.AsObject();
        var proposal = JsonNode.Parse(ProposalSchema.Json)!["$defs"]!.AsObject();

        // Act
        var differing = proposal
            .Where(d => d.Key != "unmappedNote")
            .Where(d => mapping[d.Key] is null || !JsonNode.DeepEquals(Normalize(d.Key, d.Value), Normalize(d.Key, mapping[d.Key])))
            .Select(d => d.Key)
            .ToList();

        // Assert
        Assert.That(differing, Is.Empty);
        Assert.That(proposal.Select(d => d.Key).Where(k => k != "unmappedNote"), Is.Not.Empty);
    }

    [Test]
    public void TestProposalSchema_WhenEmbedded_EqualsTheFileOnDisk()
    {
        // Arrange
        var onDisk = File.ReadAllText(Fixtures.Path("..", "..", "schemas", "ai-mapping-proposal.schema.json")).ReplaceLineEndings("\n");

        // Act
        var embedded = ProposalSchema.Json;

        // Assert
        Assert.That(embedded, Is.EqualTo(onDisk));
    }

    // Two deliberate differences: a rule's id is required in a mapping and optional in a proposal, and a function name is
    // any string in a proposal (code drops the rule with ZS5011) but one of the built-ins in a mapping. Compare the rest.
    private static JsonNode? Normalize(string key, JsonNode? node)
    {
        var copy = JsonNode.Parse(node!.ToJsonString())!;
        if (key == "rule" && copy["required"] is JsonArray required)
        {
            copy["required"] = new JsonArray(required.Where(r => r!.GetValue<string>() != "id").Select(r => (JsonNode)r!.GetValue<string>()).ToArray());
        }
        if (key == "funcExpr" && copy["properties"]?["name"] is JsonObject name)
        {
            name.Remove("enum");
            name["minLength"] = 1;
        }
        return copy;
    }
}
