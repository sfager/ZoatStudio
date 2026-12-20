using System.Text.Json.Nodes;
using ZoatStudio.Core.Abstractions;

namespace ZoatStudio.Mapping.Tests;

/// <summary>Every validator must reach the same verdict on the same documents, so they can be swapped freely.</summary>
[TestFixture]
public class JsonSchemaValidatorConformanceTests
{
    private const string Minimal = """
        { "formatVersion": "1.0", "id": "a", "name": "A",
          "source": { "root": "S" }, "target": { "root": "T" }, "rules": [] }
        """;

    private static IEnumerable<TestCaseData> Documents()
    {
        yield return new("minimal", Minimal, true);
        yield return new("schema member allowed", Minimal.Replace("{ \"formatVersion\"", "{ \"$schema\": \"x.json\", \"formatVersion\""), true);
        yield return new("missing id", Minimal.Replace("\"id\": \"a\",", ""), false);
        yield return new("unknown top-level member", Minimal.Replace("\"rules\": []", "\"rules\": [], \"extra\": 1"), false);
        yield return new("empty name", Minimal.Replace("\"name\": \"A\"", "\"name\": \"\""), false);
        yield return new("rules not an array", Minimal.Replace("\"rules\": []", "\"rules\": {}"), false);
        yield return new("bad xslt version", Minimal.Replace("\"rules\": []", "\"rules\": [], \"output\": { \"xsltVersion\": \"3.0\" }"), false);
        yield return new("good xslt version", Minimal.Replace("\"rules\": []", "\"rules\": [], \"output\": { \"xsltVersion\": \"2.0\" }"), true);
        yield return new("null schemaRef", Minimal.Replace("\"root\": \"T\"", "\"root\": \"T\", \"schemaRef\": null"), true);
        yield return new("number schemaRef", Minimal.Replace("\"root\": \"T\"", "\"root\": \"T\", \"schemaRef\": 3"), false);
        yield return new("path rule", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "path", "path": "B" } }"""), true);
        yield return new("bad node", Rule("""{ "id": "r", "target": "A", "node": "blob" }"""), false);
        yield return new("unknown kind", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "magic" } }"""), false);
        yield return new("kind after members", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "path": "B", "kind": "path" } }"""), true);
        yield return new("path missing path", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "path" } }"""), false);
        yield return new("confidence too high", Rule("""{ "id": "r", "target": "A", "node": "element", "confidence": 1.5 }"""), false);
        yield return new("confidence ok", Rule("""{ "id": "r", "target": "A", "node": "element", "confidence": 0.5 }"""), true);
        yield return new("nested func", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "func", "name": "upper", "args": [ { "kind": "const", "value": "x" } ] } }"""), true);
        yield return new("unknown func", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "func", "name": "nope", "args": [] } }"""), false);
        yield return new("empty concat", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "concat", "parts": [] } }"""), false);
        yield return new("nested child bad", Rule("""{ "id": "r", "target": "A", "node": "container", "children": [ { "id": "c", "node": "element" } ] }"""), false);
        yield return new("sort key", Rule("""{ "id": "r", "target": "A", "node": "repeat", "forEach": "B", "sort": [ { "by": "C", "order": "desc", "dataType": "number" } ] }"""), true);
        yield return new("bad sort order", Rule("""{ "id": "r", "target": "A", "node": "repeat", "forEach": "B", "sort": [ { "by": "C", "order": "up" } ] }"""), false);
        yield return new("choose", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "choose", "when": [ { "test": "B = 1", "value": { "kind": "const", "value": "x" } } ], "otherwise": { "kind": "const", "value": "y" } } }"""), true);
        yield return new("choose without when", Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "choose", "when": [] } }"""), false);
    }

    private static string Rule(string rule) => Minimal.Replace("\"rules\": []", $"\"rules\": [ {rule} ]");

    [TestCaseSource(nameof(Documents))]
    public void TestValidate_WhenDocumentGiven_AllValidatorsAgreeWithExpectedVerdict(string name, string json, bool expectedValid)
    {
        // Arrange
        var instance = JsonNode.Parse(json);

        foreach (var validator in Validators.Instances())
        {
            // Act
            var errors = validator.Validate(instance, MappingSchema.Json, "ZS2001");

            // Assert
            Assert.That(errors.Count == 0, Is.EqualTo(expectedValid), $"{validator.Name} on '{name}': {string.Join("; ", errors.Select(e => e.Message))}");
        }
    }

    [TestCaseSource(typeof(Validators), nameof(Validators.All))]
    public void TestValidate_WhenInvalid_ReportsPointerAndCode(IJsonSchemaValidator validator)
    {
        // Arrange
        var instance = JsonNode.Parse(Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "path" } }"""));

        // Act
        var errors = validator.Validate(instance, MappingSchema.Json, "ZS2001");

        // Assert
        Assert.That(errors, Is.Not.Empty);
        Assert.That(errors.All(d => d.Code == "ZS2001" && d.Location is { Path: not null }), Is.True);
    }

    [Test]
    public void TestValidate_WhenSchemaUsesUnsupportedKeyword_HandWrittenValidatorRefuses()
    {
        // Arrange
        var validator = new HandWrittenJsonSchemaValidator();
        const string schema = """{ "type": "string", "pattern": "^a" }""";

        // Act
        var exception = Assert.Throws<NotSupportedException>(() => validator.Validate(JsonNode.Parse("\"a\""), schema, "ZS2001"));

        // Assert
        Assert.That(exception.Message, Does.Contain("pattern"));
    }

    [Test]
    public void TestValidate_WhenKindIsUnknown_HandWrittenValidatorPointsAtKind()
    {
        // Arrange
        var instance = JsonNode.Parse(Rule("""{ "id": "r", "target": "A", "node": "element", "value": { "kind": "magic" } }"""));

        // Act
        var errors = new HandWrittenJsonSchemaValidator().Validate(instance, MappingSchema.Json, "ZS2001");

        // Assert
        Assert.That(errors.Single().Location?.Path, Is.EqualTo("/rules/0/value/kind"));
    }
}
