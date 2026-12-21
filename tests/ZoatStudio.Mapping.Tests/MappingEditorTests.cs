using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Schema;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class MappingEditorTests
{
    private static readonly MappingSerializer Serializer = new(new HandWrittenJsonSchemaValidator());

    private static (SchemaModel Source, SchemaModel Target) CustomerPerson() => (
        Analyze(Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), "Customer"),
        Analyze(Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), "Person"));

    private static SchemaModel Analyze(string xsd, string root)
    {
        var result = new SchemaAnalyzer().Analyze(new SchemaInput([new SchemaSource("s.xsd", xsd)], [], root));
        Assert.That(result.Model, Is.Not.Null);
        return result.Model!;
    }

    private static SchemaNode Find(SchemaNode root, string path) =>
        Walk(root).First(n => n.Path == path);

    private static IEnumerable<SchemaNode> Walk(SchemaNode node) => new[] { node }.Concat(node.Children.SelectMany(Walk));

    private static MappingDefinition Empty(string sourceRoot = "Customer", string targetRoot = "Person",
        Dictionary<string, string>? sourceNs = null, Dictionary<string, string>? targetNs = null) => new(
        MappingDefinition.CurrentFormatVersion, "m", "M",
        new DocumentSpec(sourceRoot, sourceNs ?? [], null, []), new DocumentSpec(targetRoot, targetNs ?? [], null, []),
        new OutputOptions(), [], [], [], new UnmappedPaths([], []), []);

    private static void AssertSchemaValid(MappingDefinition definition)
    {
        var loaded = Serializer.Deserialize(Serializer.Serialize(definition));
        Assert.That(loaded.Succeeded, Is.True, string.Join("; ", loaded.Diagnostics.Select(d => d.Message)));
    }

    private static MappingRule Rule(MappingDefinition definition, string id) => ZoatStudio.Mapping.RuleIds.All(definition.Rules).Single(r => r.Id == id);

    /// <summary>Applies a drop and checks the result is accepted by the mapping schema.</summary>
    private static MappingDefinition Drop(MappingEditor editor, MappingDefinition definition, SchemaNode source, SchemaNode target)
    {
        var result = editor.MapNode(definition, source, target);
        Assert.That(result.Succeeded, Is.True, result.Problem?.Message);
        AssertSchemaValid(result.Definition);
        return result.Definition;
    }

    [Test]
    public void TestMapNode_WhenMappingIsEmpty_CreatesTheRootContainerAndTheElementRuleWithARelativePath()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);

        // Act
        var result = Drop(editor, Empty(), Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));

        // Assert
        var root = result.Rules.Single();
        Assert.That((root.Id, root.Target, root.Node, root.Context), Is.EqualTo(("r-person", "Person", RuleNode.Container, "/Customer")));
        var rule = root.Children!.Single();
        Assert.That((rule.Id, rule.Target, rule.Node, rule.Status, rule.Origin), Is.EqualTo(("r-person-fullname", "FullName", RuleNode.Element, RuleStatus.Approved, RuleOrigin.User)));
        Assert.That(rule.Value, Is.EqualTo(new PathExpr("FirstName")));
    }

    [Test]
    public void TestMapNode_WhenDroppingIntoANestedTarget_CreatesTheMissingContainersAndPathsRelativeToTheirContext()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));

        // Act
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));

        // Assert
        var location = Rule(definition, "r-person-location");
        Assert.That((location.Node, location.Context), Is.EqualTo((RuleNode.Container, "Address")));
        Assert.That(Rule(definition, "r-person-location-streetaddress").Value, Is.EqualTo(new PathExpr("Street")), "relative to the Address context, not to Customer");
    }

    [Test]
    public void TestMapNode_WhenSourceIsOutsideTheCurrentContext_UsesParentSteps()
    {
        // Arrange: Location has context Address; map Customer/FirstName into it.
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));

        // Act
        definition = Drop(editor, definition, Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/Location/StreetAddress"));

        // Assert
        Assert.That(Rule(definition, "r-person-location-streetaddress").Value, Is.EqualTo(new PathExpr("../FirstName")));
    }

    [Test]
    public void TestMapNode_WhenDropsComeInAnyOrder_ChildrenFollowTheTargetSchemaOrder()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);

        // Act
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address/City"), Find(target.Root, "/Person/Location/CityName"));
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));
        definition = Drop(editor, definition, Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));

        // Assert
        Assert.That(definition.Rules.Single().Children!.Select(r => r.Target), Is.EqualTo(new[] { "FullName", "Location" }));
        Assert.That(Rule(definition, "r-person-location").Children!.Select(r => r.Target), Is.EqualTo(new[] { "StreetAddress", "CityName" }));
    }

    [Test]
    public void TestMapNode_WhenTargetAlreadyHasARule_UpdatesItInsteadOfAddingAnother()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));
        definition = editor.UpdateRule(definition, "r-person-fullname", r => r with { Status = RuleStatus.Suggested, Origin = RuleOrigin.Ai, Confidence = 0.4, Notes = "keep me" }).Definition;

        // Act
        definition = Drop(editor, definition, Find(source.Root, "/Customer/LastName"), Find(target.Root, "/Person/FullName"));

        // Assert
        var rule = definition.Rules.Single().Children!.Single();
        Assert.That(rule.Id, Is.EqualTo("r-person-fullname"));
        Assert.That(rule.Value, Is.EqualTo(new PathExpr("LastName")));
        Assert.That((rule.Status, rule.Origin, rule.Confidence, rule.Notes), Is.EqualTo((RuleStatus.Approved, RuleOrigin.User, (double?)null, "keep me")));
    }

    [Test]
    public void TestMapNode_WhenSourceIsAnAttribute_UsesAnAtStepInThePath()
    {
        // Arrange: customer @id onto the Person's FullName leaf (an element) is fine; the path keeps the '@'.
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);

        // Act
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/@id"), Find(target.Root, "/Person/FullName"));

        // Assert
        Assert.That(Rule(definition, "r-person-fullname").Value, Is.EqualTo(new PathExpr("@id")));
    }

    [Test]
    public void TestMapNode_WhenRepeatingSourceHitsASingleTarget_RefusesWithZS2055AndChangesNothing()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var before = Empty();

        // Act
        var result = editor.MapNode(before, Find(source.Root, "/Customer/Orders/Order"), Find(target.Root, "/Person/FullName"));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2055"));
        Assert.That(result.Definition, Is.SameAs(before));
    }

    [TestCase("/Customer/Address", "/Person/FullName", "ZS2054", Description = "container onto a leaf")]
    [TestCase("/Customer/FirstName", "/Person/Location", "ZS2054", Description = "leaf onto a container")]
    public void TestMapNode_WhenKindsDoNotFit_RefusesWithZS2054(string sourcePath, string targetPath, string code)
    {
        // Arrange
        var (source, target) = CustomerPerson();

        // Act
        var result = new MappingEditor(source, target).MapNode(Empty(), Find(source.Root, sourcePath), Find(target.Root, targetPath));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo(code));
    }

    [Test]
    public void TestMapNode_WhenBothSidesRepeat_CreatesARepeatRuleWithForEachAndSimpleItemsGetADotValue()
    {
        // Arrange
        var scenario = Fixtures.Path("scenarios", "repeating-collection");
        var source = Analyze(File.ReadAllText(Path.Combine(scenario, "source.xsd")), "Library");
        var target = Analyze(File.ReadAllText(Path.Combine(scenario, "target.xsd")), "Catalog");
        var editor = new MappingEditor(source, target);

        // Act
        var definition = Drop(editor, Empty("Library", "Catalog"), Find(source.Root, "/Library/Book"), Find(target.Root, "/Catalog/Item"));
        definition = Drop(editor, definition, Find(source.Root, "/Library/Book/Author"), Find(target.Root, "/Catalog/Item/Authors/Author"));

        // Assert
        var item = Rule(definition, "r-catalog-item");
        Assert.That((item.Node, item.ForEach, item.Value), Is.EqualTo((RuleNode.Repeat, "Book", (ValueExpr?)null)));
        Assert.That(item.Children!.Select(c => c.Id), Is.EqualTo(new[] { "r-catalog-item-authors" }), "the Authors container went under the repeat, which had an empty children list");
        var author = Rule(definition, "r-catalog-item-authors-author");
        Assert.That((author.Node, author.ForEach, author.Value), Is.EqualTo((RuleNode.Repeat, "Author", (ValueExpr?)new PathExpr("."))));
        Assert.That(Rule(definition, "r-catalog-item-authors").Node, Is.EqualTo(RuleNode.Container));
    }

    [Test]
    public void TestMapNode_WhenOnlyTheTargetRepeats_MakesARepeatOverTheSingleSourceNode()
    {
        // Arrange
        var scenario = Fixtures.Path("scenarios", "repeating-collection");
        var source = Analyze(File.ReadAllText(Path.Combine(scenario, "source.xsd")), "Library");
        var target = Analyze(File.ReadAllText(Path.Combine(scenario, "target.xsd")), "Catalog");
        var singleSource = Walk(source.Root).First(n => n.Name == "Title");

        // Act: Title (single) onto Authors/Author (repeating, simple)
        var definition = Drop(new MappingEditor(source, target), Empty("Library", "Catalog"), singleSource, Find(target.Root, "/Catalog/Item/Authors/Author"));

        // Assert
        var author = Rule(definition, "r-catalog-item-authors-author");
        Assert.That((author.Node, author.Value), Is.EqualTo((RuleNode.Repeat, (ValueExpr?)new PathExpr("."))));
        Assert.That(author.ForEach, Does.EndWith("Title"));
    }

    [Test]
    public void TestMapNode_WhenNamespacesAreMissing_DeclaresThemAndWritesPrefixedNames()
    {
        // Arrange
        var scenario = Fixtures.Path("scenarios", "namespaces");
        var source = Analyze(File.ReadAllText(Path.Combine(scenario, "source.xsd")), "Customer");
        var target = Analyze(File.ReadAllText(Path.Combine(scenario, "target.xsd")), "Person");
        var name = Walk(source.Root).First(n => n.Name == "Name");
        var fullName = Walk(target.Root).First(n => n.Name == "FullName");

        // Act
        var definition = Drop(new MappingEditor(source, target), Empty("c:Customer", "p:Person"), name, fullName);

        // Assert
        Assert.That(definition.Source.Namespaces.Values, Does.Contain("urn:example:customer"));
        Assert.That(definition.Target.Namespaces.Values, Does.Contain("urn:example:person"));
        var sourcePrefix = definition.Source.Namespaces.Single(p => p.Value == "urn:example:customer").Key;
        var targetPrefix = definition.Target.Namespaces.Single(p => p.Value == "urn:example:person").Key;
        var root = definition.Rules.Single();
        Assert.That(root.Target, Is.EqualTo($"{targetPrefix}:Person"));
        Assert.That(root.Context, Is.EqualTo($"/{sourcePrefix}:Customer"));
        Assert.That(root.Children!.Single().Target, Is.EqualTo($"{targetPrefix}:FullName"));
        Assert.That(root.Children!.Single().Value, Is.EqualTo(new PathExpr($"{sourcePrefix}:Name")));
        Assert.That(new MappingValidator().Validate(definition, source, target).Where(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error && d.Code != "ZS2026"), Is.Empty);
    }

    [Test]
    public void TestMapNode_WhenThePrefixIsTakenByAnotherNamespaceOnTheOtherSide_PicksADifferentPrefix()
    {
        // Arrange
        var scenario = Fixtures.Path("scenarios", "namespaces");
        var source = Analyze(File.ReadAllText(Path.Combine(scenario, "source.xsd")), "Customer");
        var target = Analyze(File.ReadAllText(Path.Combine(scenario, "target.xsd")), "Person");
        var sourcePreferred = source.Namespaces.First(p => p.Value == "urn:example:customer" && p.Key.Length > 0).Key;
        var definition = Empty("c:Customer", "p:Person", targetNs: new() { [sourcePreferred] = "urn:something:else" });

        // Act
        var result = Drop(new MappingEditor(source, target), definition,
            Walk(source.Root).First(n => n.Name == "Name"), Walk(target.Root).First(n => n.Name == "FullName"));

        // Assert
        var assigned = result.Source.Namespaces.Single(p => p.Value == "urn:example:customer").Key;
        Assert.That(assigned, Is.Not.EqualTo(sourcePreferred));
        Assert.That(new MappingValidator().Validate(result, source, target).Select(d => d.Code), Does.Not.Contain("ZS2019"));
    }

    [Test]
    public void TestMapNode_WhenAParentContextCannotBeResolved_RefusesWithZS2056()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));
        definition = editor.UpdateRule(definition, "r-person-location", r => r with { Context = "Address[1]" }).Definition;

        // Act
        var result = editor.MapNode(definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2056"));
        Assert.That(result.Definition, Is.SameAs(definition));
    }

    [Test]
    public void TestMapNode_WhenAnAncestorRuleIsAnElement_RefusesInsteadOfNestingUnderIt()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));
        definition = editor.SetNodeType(definition, "r-person-location", RuleNode.Element).Definition;

        // Act
        var result = editor.MapNode(definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2054"));
    }

    [Test]
    public void TestMapNode_WhenGivenNodesFromAnotherSchema_RefusesWithZS2057()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var foreign = Analyze(Fixtures.Read("scenarios", "repeating-collection", "source.xsd"), "Library");

        // Act
        var result = new MappingEditor(source, target).MapNode(Empty(), Find(foreign.Root, "/Library/Book"), Find(target.Root, "/Person/FullName"));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2057"));
    }

    [Test]
    public void TestAddRule_WhenTargetsAreLeafContainerAndRepeating_MakesConstantContainerAndRefuses()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);

        // Act
        var leaf = editor.AddRule(Empty(), Find(target.Root, "/Person/FullName"));
        var container = editor.AddRule(leaf.Definition, Find(target.Root, "/Person/Location"));
        AssertSchemaValid(container.Definition);

        // Assert
        Assert.That(Rule(container.Definition, "r-person-fullname").Value, Is.EqualTo(new ConstExpr("")));
        Assert.That(Rule(container.Definition, "r-person-location").Node, Is.EqualTo(RuleNode.Container));
        Assert.That(container.Definition.Rules.Single().Children!.Select(r => r.Target), Is.EqualTo(new[] { "FullName", "Location" }));
    }

    [Test]
    public void TestAddRule_WhenTheTargetRepeats_RefusesWithZS2054()
    {
        // Arrange
        var scenario = Fixtures.Path("scenarios", "repeating-collection");
        var source = Analyze(File.ReadAllText(Path.Combine(scenario, "source.xsd")), "Library");
        var target = Analyze(File.ReadAllText(Path.Combine(scenario, "target.xsd")), "Catalog");

        // Act
        var result = new MappingEditor(source, target).AddRule(Empty("Library", "Catalog"), Find(target.Root, "/Catalog/Item"));

        // Assert
        Assert.That(result.Problem!.Code, Is.EqualTo("ZS2054"));
    }

    [Test]
    public void TestSetNodeType_WhenChangingBetweenKinds_KeepsEveryRuleValidAgainstTheMappingSchema()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));

        foreach (var kind in new[] { RuleNode.Container, RuleNode.Repeat, RuleNode.Attribute, RuleNode.Element })
        {
            // Act
            var result = editor.SetNodeType(definition, "r-person-fullname", kind);
            definition = result.Definition;

            // Assert
            AssertSchemaValid(definition);
            var rule = Rule(definition, "r-person-fullname");
            Assert.That(rule.Node, Is.EqualTo(kind));
            Assert.That(rule.Target.StartsWith('@'), Is.EqualTo(kind == RuleNode.Attribute), kind.ToString());
            // In this sequence the repeat comes from a container (no value), so it keeps the list; elements and attributes have none.
            Assert.That(rule.Children is not null, Is.EqualTo(kind is RuleNode.Container or RuleNode.Repeat), kind.ToString());
            if (kind is RuleNode.Element or RuleNode.Attribute)
            {
                Assert.That(rule.Value, Is.Not.Null);
            }
            if (kind == RuleNode.Container)
            {
                Assert.That(rule.Value, Is.Null);
            }
            if (kind == RuleNode.Repeat)
            {
                Assert.That(rule.ForEach, Is.Not.Empty);
            }
        }
    }

    [Test]
    public void TestRemoveRule_WhenRuleHasChildrenAndAnOverride_RemovesThemAll()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));
        definition = definition with { Overrides = [new XsltOverride("r-person-location-streetaddress", "<x/>")] };

        // Act
        var result = editor.RemoveRule(definition, "r-person-location");

        // Assert
        Assert.That(ZoatStudio.Mapping.RuleIds.All(result.Definition.Rules).Select(r => r.Id), Is.EqualTo(new[] { "r-person" }));
        Assert.That(result.Definition.Overrides, Is.Empty);
        AssertSchemaValid(result.Definition);
    }

    [Test]
    public void TestRemoveRuleAndUpdateRule_WhenIdIsUnknown_ReportZS2057()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);

        // Act
        var removed = editor.RemoveRule(Empty(), "nope");
        var updated = editor.UpdateRule(Empty(), "nope", r => r);

        // Assert
        Assert.That(removed.Problem!.Code, Is.EqualTo("ZS2057"));
        Assert.That(updated.Problem!.Code, Is.EqualTo("ZS2057"));
    }

    [Test]
    public void TestUpdateRule_WhenTheChangeAltersTheId_KeepsTheOriginalId()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Drop(editor, Empty(), Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));

        // Act
        var result = editor.UpdateRule(definition, "r-person-fullname", r => r with { Id = "other" });

        // Assert
        Assert.That(Rule(result.Definition, "r-person-fullname"), Is.Not.Null);
    }

    [Test]
    public void TestMapNode_WhenCustomerToPersonIsBuiltFromEmpty_ValidatesWithoutErrorsAndMatchesTheFixtureRules()
    {
        // Arrange
        var (source, target) = CustomerPerson();
        var editor = new MappingEditor(source, target);
        var definition = Empty();

        // Act
        definition = Drop(editor, definition, Find(source.Root, "/Customer/FirstName"), Find(target.Root, "/Person/FullName"));
        definition = editor.SetValue(definition, "r-person-fullname", new ConcatExpr([new PathExpr("FirstName"), new PathExpr("LastName")], " ")).Definition;
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address"), Find(target.Root, "/Person/Location"));
        definition = editor.UpdateRule(definition, "r-person-location", r => r with { EmitWhen = "Address" }).Definition;
        definition = Drop(editor, definition, Find(source.Root, "/Customer/Address/Street"), Find(target.Root, "/Person/Location/StreetAddress"));

        // Assert
        AssertSchemaValid(definition);
        var errors = new MappingValidator().Validate(definition, source, target).Where(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error);
        Assert.That(errors, Is.Empty);
        var fixture = Serializer.Deserialize(Fixtures.Read("projects", "customer-integration", "mappings", "customer-to-person.mapping.json")).Definition!;
        // The same structure as the fixture's approved rules, rule by rule (ids differ: the fixture's are hand-written).
        static IEnumerable<(string Target, RuleNode Node, string? Context, string? EmitWhen, string Value)> Shape(IEnumerable<MappingRule> rules) =>
            ZoatStudio.Mapping.RuleIds.All(rules).Where(r => r.Status == RuleStatus.Approved).Select(r => (r.Target, r.Node, r.Context, r.EmitWhen, ValueExprs.Summary(r.Value)));
        Assert.That(Shape(definition.Rules), Is.EqualTo(Shape(fixture.Rules)));
    }

    [Test]
    public void TestMapNode_WhenEveryFixtureScenarioIsUsed_EveryPathItWritesResolvesBackToTheDroppedSourceNode()
    {
        var checkedPairs = 0;
        foreach (var directory in Directory.GetDirectories(Fixtures.Path("scenarios")))
        {
            // Arrange
            var loaded = Serializer.Deserialize(File.ReadAllText(Path.Combine(directory, "mapping.json")));
            if (!loaded.Succeeded || loaded.Definition!.Source.SchemaRef is null || loaded.Definition.Target.SchemaRef is null)
            {
                continue;
            }
            var definition = loaded.Definition;
            var source = Analyze(File.ReadAllText(Path.Combine(directory, definition.Source.SchemaRef!)), definition.Source.Root.Split(':')[^1]);
            var target = Analyze(File.ReadAllText(Path.Combine(directory, definition.Target.SchemaRef!)), definition.Target.Root.Split(':')[^1]);
            var editor = new MappingEditor(source, target);

            foreach (var sourceNode in Walk(source.Root))
            {
                foreach (var targetNode in Walk(target.Root))
                {
                    // Act
                    var result = editor.MapNode(definition, sourceNode, targetNode);
                    if (!result.Succeeded)
                    {
                        Assert.That(result.Problem!.Code, Is.AnyOf("ZS2054", "ZS2055", "ZS2056", "ZS2057"), directory);
                        continue;
                    }

                    // Assert: the new rule's own path leads to the source node it was dropped from.
                    checkedPairs++;
                    var after = result.Definition;
                    var sourceResolver = new SchemaPathResolver(source, after.Source.Namespaces);
                    var rule = Rule(after, result.RuleId!);
                    var parentContext = ParentContext(after, sourceResolver, rule.Id);
                    var path = rule.Node switch
                    {
                        RuleNode.Repeat => rule.ForEach,
                        RuleNode.Container => rule.Context,
                        _ => (rule.Value as PathExpr)?.Path,
                    };
                    var resolved = sourceResolver.Resolve(parentContext, path!);
                    Assert.That(resolved.Resolution, Is.EqualTo(PathResolution.Found), $"{Path.GetFileName(directory)}: {sourceNode.Path} -> {targetNode.Path} wrote '{path}'");
                    Assert.That(resolved.Stack[^1].Path, Is.EqualTo(sourceNode.Path), $"{Path.GetFileName(directory)}: {sourceNode.Path} -> {targetNode.Path} wrote '{path}'");
                }
            }
        }
        Assert.That(checkedPairs, Is.GreaterThan(100));
    }

    /// <summary>The source context that the rule with this id sits in, found by walking the definition the same way the editor does.</summary>
    private static IReadOnlyList<SchemaNode> ParentContext(MappingDefinition definition, SchemaPathResolver resolver, string id)
    {
        IReadOnlyList<SchemaNode>? Find(IReadOnlyList<MappingRule> rules, IReadOnlyList<SchemaNode> parent)
        {
            foreach (var rule in rules)
            {
                if (rule.Id == id)
                {
                    return parent;
                }
                var own = RuleContexts.Effective(resolver, parent, rule);
                if (own is not null && Find(rule.Children ?? [], own) is { } inside)
                {
                    return inside;
                }
            }
            return null;
        }
        return Find(definition.Rules, SchemaPathResolver.Document) ?? throw new InvalidOperationException("rule not found");
    }
}
