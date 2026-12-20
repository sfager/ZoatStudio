using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class MappingSerializerTests
{
    private const string Minimal = """
        { "formatVersion": "1.0", "id": "a", "name": "A",
          "source": { "root": "S" }, "target": { "root": "T" },
          "rules": [ { "id": "r", "target": "X", "node": "element", "value": { "kind": "const", "value": "v" } } ] }
        """;

    [TestCaseSource(typeof(Validators), nameof(Validators.All))]
    public void TestDeserialize_WhenGuideExampleLoaded_ReadsEveryRule(IJsonSchemaValidator validator)
    {
        // Arrange
        var serializer = new MappingSerializer(validator);

        // Act
        var result = serializer.Deserialize(Fixtures.Read("mapping", "customer-to-person.mapping.json"), "customer-to-person.mapping.json");

        // Assert
        Assert.That(result.Diagnostics, Is.Empty);
        var definition = result.Definition!;
        Assert.That(definition.Id, Is.EqualTo("customer-to-person"));
        var person = definition.Rules.Single();
        Assert.That(person.Node, Is.EqualTo(RuleNode.Container));
        var fullName = person.Children![0];
        Assert.That(fullName.Value, Is.TypeOf<ConcatExpr>());
        Assert.That(((ConcatExpr)fullName.Value!).Parts, Has.Count.EqualTo(2));
        Assert.That(((ConcatExpr)fullName.Value!).Separator, Is.EqualTo(" "));
        Assert.That(fullName.Origin, Is.EqualTo(RuleOrigin.Ai));
        Assert.That(person.Children[1].Children![1].Status, Is.EqualTo(RuleStatus.Suggested));
        Assert.That(definition.Unmapped.Source, Is.EqualTo(new[] { "/Customer/@id" }));
    }

    [TestCaseSource(typeof(Validators), nameof(Validators.All))]
    public void TestSerialize_WhenGuideExampleRoundTripped_ReproducesTheFileExactly(IJsonSchemaValidator validator)
    {
        // Arrange
        var serializer = new MappingSerializer(validator);
        var original = Fixtures.Read("mapping", "customer-to-person.mapping.json");
        var definition = serializer.Deserialize(original).Definition!;

        // Act
        var written = serializer.Serialize(definition, "../../schemas/mapping-definition.schema.json");

        // Assert
        Assert.That(written, Is.EqualTo(original.Replace("\r\n", "\n")));
        Assert.That(written, Does.Not.Contain("\r"));
    }

    [Test]
    public void TestDeserialize_WhenStatusAndOriginOmitted_DefaultsToApprovedAndUser()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());

        // Act
        var rule = serializer.Deserialize(Minimal).Definition!.Rules.Single();

        // Assert
        Assert.That(rule.Status, Is.EqualTo(RuleStatus.Approved));
        Assert.That(rule.Origin, Is.EqualTo(RuleOrigin.User));
    }

    [Test]
    public void TestDeserialize_WhenOptionalMembersOmitted_UsesEmptyListsAndDefaultOutput()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());

        // Act
        var definition = serializer.Deserialize(Minimal).Definition!;

        // Assert
        Assert.That(definition.Parameters, Is.Empty);
        Assert.That(definition.LookupTables, Is.Empty);
        Assert.That(definition.Overrides, Is.Empty);
        Assert.That(definition.Unmapped.Source, Is.Empty);
        Assert.That(definition.Source.SampleRefs, Is.Empty);
        Assert.That(definition.Output, Is.EqualTo(new OutputOptions()));
    }

    [Test]
    public void TestDeserialize_WhenXsltVersionIsTwo_ReadsAndWritesItAsText()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());
        var json = Minimal.Replace("\"rules\"", "\"output\": { \"xsltVersion\": \"2.0\" }, \"rules\"");

        // Act
        var definition = serializer.Deserialize(json).Definition!;
        var written = serializer.Serialize(definition);

        // Assert
        Assert.That(definition.Output.XsltVersion, Is.EqualTo(XsltVersion.V2_0));
        Assert.That(written, Does.Contain("\"xsltVersion\": \"2.0\""));
    }

    [Test]
    public void TestDeserialize_WhenFormatVersionUnknown_ReturnsZS2002()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());

        // Act
        var result = serializer.Deserialize(Minimal.Replace("\"1.0\"", "\"9.9\""), "m.json");

        // Assert
        Assert.That(result.Definition, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2002"));
        Assert.That(result.Diagnostics.Single().Location?.File, Is.EqualTo("m.json"));
    }

    [Test]
    public void TestDeserialize_WhenNotJson_ReturnsZS2003()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());

        // Act
        var result = serializer.Deserialize("{ nope");

        // Assert
        Assert.That(result.Definition, Is.Null);
        Assert.That(result.Diagnostics.Single().Code, Is.EqualTo("ZS2003"));
    }

    [TestCaseSource(typeof(Validators), nameof(Validators.All))]
    public void TestDeserialize_WhenRuleBreaksSchema_ReturnsZS2001WithPointer(IJsonSchemaValidator validator)
    {
        // Arrange
        var serializer = new MappingSerializer(validator);
        var json = Minimal.Replace("\"node\": \"element\"", "\"node\": \"blob\"");

        // Act
        var result = serializer.Deserialize(json, "m.json");

        // Assert
        Assert.That(result.Definition, Is.Null);
        Assert.That(result.Diagnostics, Is.Not.Empty);
        Assert.That(result.Diagnostics.All(d => d.Code == "ZS2001" && d.Location is { File: "m.json" }), Is.True);
        Assert.That(result.Diagnostics.Select(d => d.Location!.Path), Does.Contain("/rules/0/node"));
    }

    [Test]
    public void TestDeserialize_WhenKindIsNotFirstMember_StillLoads()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());
        var json = Minimal.Replace("{ \"kind\": \"const\", \"value\": \"v\" }", "{ \"value\": \"v\", \"kind\": \"const\" }");

        // Act
        var result = serializer.Deserialize(json);

        // Assert
        Assert.That(result.Definition!.Rules.Single().Value, Is.EqualTo(new ConstExpr("v")));
    }

    [Test]
    public void TestSerialize_WhenCalledTwice_GivesIdenticalText()
    {
        // Arrange
        var serializer = new MappingSerializer(new HandWrittenJsonSchemaValidator());
        var definition = serializer.Deserialize(Minimal).Definition!;

        // Act
        var first = serializer.Serialize(definition);
        var second = serializer.Serialize(serializer.Deserialize(first).Definition!);

        // Assert
        Assert.That(second, Is.EqualTo(first));
    }

    [Test]
    public void TestMappingSchema_WhenReadFromDisk_EqualsEmbeddedCopy()
    {
        // Arrange
        var onDisk = File.ReadAllText(Path.Combine(Fixtures.Path("..", ".."), "schemas", "mapping-definition.schema.json"));

        // Act
        var embedded = MappingSchema.Json;

        // Assert
        Assert.That(embedded.ReplaceLineEndings("\n"), Is.EqualTo(onDisk.ReplaceLineEndings("\n")));
    }
}
