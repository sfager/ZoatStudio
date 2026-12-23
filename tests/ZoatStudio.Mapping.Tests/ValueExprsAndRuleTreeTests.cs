using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Schema;
using ZoatStudio.Schema;

namespace ZoatStudio.Mapping.Tests;

[TestFixture]
public class ValueExprsTests
{
    private static readonly MappingSerializer Serializer = new(new HandWrittenJsonSchemaValidator());

    private static MappingDefinition WithDeclarations(ValueExpr value) => new(
        MappingDefinition.CurrentFormatVersion, "m", "M",
        new DocumentSpec("A", new Dictionary<string, string>(), null, []), new DocumentSpec("B", new Dictionary<string, string>(), null, []),
        new OutputOptions(), [new MappingRule("r", "B", RuleNode.Element, Value: value)],
        [new StylesheetParameter("p", "string")], [new LookupTable("t", new Dictionary<string, string> { ["a"] = "b" })], new UnmappedPaths([], []), []);

    [TestCaseSource(nameof(AllKinds))]
    public void TestCreate_WhenAnyKindIsCreated_PassesTheMappingSchema(string kind)
    {
        // Arrange
        var definition = WithDeclarations(new ConstExpr(""));

        // Act
        var expression = ValueExprs.Create(kind, definition);

        // Assert
        Assert.That(ValueExprs.KindOf(expression), Is.EqualTo(kind));
        Assert.That(Serializer.CheckSchema(WithDeclarations(expression)), Is.Empty, kind);
    }

    [TestCaseSource(nameof(AllKinds))]
    public void TestCreate_WhenChangingKindFromAPath_KeepsThePathAndStaysValid(string kind)
    {
        // Arrange
        var definition = WithDeclarations(new ConstExpr(""));

        // Act
        var expression = ValueExprs.Create(kind, definition, new PathExpr("Address/City"));

        // Assert
        Assert.That(Serializer.CheckSchema(WithDeclarations(expression)), Is.Empty, kind);
        if (kind is not ("param" or "const"))
        {
            Assert.That(System.Text.Json.JsonSerializer.Serialize(expression, MappingJson.Options), Does.Contain("Address/City"), kind);
        }
    }

    [Test]
    public void TestCreate_WhenParametersOrTablesAreMissing_ThrowsAndIsAvailableSaysSo()
    {
        // Arrange
        var empty = WithDeclarations(new ConstExpr("")) with { Parameters = [], LookupTables = [] };

        // Act / Assert
        Assert.That(ValueExprs.IsAvailable("param", empty), Is.False);
        Assert.That(ValueExprs.IsAvailable("lookup", empty), Is.False);
        Assert.That(ValueExprs.IsAvailable("path", empty), Is.True);
        Assert.Throws<InvalidOperationException>(() => ValueExprs.Create("param", empty));
        Assert.Throws<InvalidOperationException>(() => ValueExprs.Create("lookup", empty));
    }

    [TestCaseSource(nameof(FunctionNames))]
    public void TestFunction_WhenAnyBuiltInIsCreated_HasAnArgumentCountTheValidatorAccepts(string name)
    {
        // Arrange / Act
        var function = ValueExprs.Function(name, [new PathExpr("x")]);

        // Assert
        var (min, max) = MappingValidator.ArityOf(name)!.Value;
        Assert.That(function.Args.Count, Is.InRange(min, max));
        Assert.That(Serializer.CheckSchema(WithDeclarations(function)), Is.Empty);
    }

    [Test]
    public void TestFunction_WhenNameIsUnknown_Throws() =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ValueExprs.Function("nope", []));

    [Test]
    public void TestSummary_WhenNested_ReadsLeftToRight()
    {
        // Arrange
        var expression = new ConcatExpr([new FuncExpr("upper", [new PathExpr("First")]), new ConstExpr("!")], " ");

        // Act / Assert
        Assert.That(ValueExprs.Summary(expression), Is.EqualTo("upper(First) +\" \"+ \"!\""));
    }

    public static IEnumerable<string> AllKinds => ValueExprs.Kinds;

    public static IEnumerable<string> FunctionNames => MappingValidator.FunctionNames;
}

[TestFixture]
public class RuleTreeBuilderTests
{
    private static SchemaModel Person() => new SchemaAnalyzer().Analyze(new SchemaInput(
        [new SchemaSource("p.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"))], [], "Person")).Model!;

    private static MappingDefinition Definition(params MappingRule[] rules) => new(
        MappingDefinition.CurrentFormatVersion, "m", "M",
        new DocumentSpec("Customer", new Dictionary<string, string>(), null, []), new DocumentSpec("Person", new Dictionary<string, string>(), null, []),
        new OutputOptions(), rules, [], [], new UnmappedPaths([], []), []);

    [Test]
    public void TestBuild_WhenNothingIsMapped_ShowsEveryTargetNodeWithNoRules()
    {
        // Arrange / Act
        var tree = RuleTreeBuilder.Build(Definition(), Person());

        // Assert
        var root = tree.Single();
        Assert.That(root.Schema!.Name, Is.EqualTo("Person"));
        Assert.That(root.Children.Select(c => c.Schema!.Name), Is.EqualTo(new[] { "FullName", "Location" }));
        Assert.That(root.Children[1].Children.Select(c => c.Schema!.Name), Is.EqualTo(new[] { "StreetAddress", "CityName" }));
        Assert.That(tree.Concat(root.Children).Concat(root.Children[1].Children).All(n => !n.IsMapped), Is.True);
    }

    [Test]
    public void TestBuild_WhenRulesExist_AttachesThemToTheirTargetNodes()
    {
        // Arrange
        var definition = Definition(new MappingRule("r-p", "Person", RuleNode.Container, Children:
        [
            new MappingRule("r-n", "FullName", RuleNode.Element, Value: new PathExpr("First")),
            new MappingRule("r-l", "Location", RuleNode.Container, Children: [new MappingRule("r-s", "StreetAddress", RuleNode.Element, Value: new PathExpr("S"))]),
        ]));

        // Act
        var root = RuleTreeBuilder.Build(definition, Person()).Single();

        // Assert
        Assert.That(root.Rules.Single().Id, Is.EqualTo("r-p"));
        Assert.That(root.Children[0].Rules.Single().Id, Is.EqualTo("r-n"));
        Assert.That(root.Children[1].Children[0].Rules.Single().Id, Is.EqualTo("r-s"));
        Assert.That(root.Children[1].Children[1].IsMapped, Is.False, "CityName stays visible as an unmapped target");
    }

    [Test]
    public void TestBuild_WhenARuleTargetsANodeThatDoesNotExist_ShowsItAsAnOrphanWithItsChildren()
    {
        // Arrange
        var definition = Definition(new MappingRule("r-p", "Person", RuleNode.Container, Children:
        [
            new MappingRule("r-x", "Missing", RuleNode.Container, Children: [new MappingRule("r-y", "Deeper", RuleNode.Element, Value: new PathExpr("a"))]),
        ]));

        // Act
        var root = RuleTreeBuilder.Build(definition, Person()).Single();

        // Assert
        var orphan = root.Children.Last();
        Assert.That((orphan.Schema, orphan.Rules.Single().Id), Is.EqualTo(((SchemaNode?)null, "r-x")));
        Assert.That(orphan.Children.Single().Rules.Single().Id, Is.EqualTo("r-y"));
    }

    [Test]
    public void TestBuild_WhenARootRuleDoesNotMatchTheTargetRoot_ShowsItAsAnOrphanBesideTheRoot()
    {
        // Arrange
        var definition = Definition(new MappingRule("r-wrong", "Nope", RuleNode.Container, Children: []));

        // Act
        var tree = RuleTreeBuilder.Build(definition, Person());

        // Assert
        Assert.That(tree.Select(n => n.Schema?.Name), Is.EqualTo(new string?[] { "Person", null }));
        Assert.That(tree[1].Rules.Single().Id, Is.EqualTo("r-wrong"));
    }
}

[TestFixture]
public class RuleTreeFilterTests
{
    private static readonly IReadOnlySet<string> None = new HashSet<string>();

    private static IReadOnlyList<RuleTreeNode> Tree()
    {
        var person = new SchemaAnalyzer().Analyze(new SchemaInput(
            [new SchemaSource("p.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"))], [], "Person")).Model!;
        var definition = new MappingDefinition(
            MappingDefinition.CurrentFormatVersion, "m", "M",
            new DocumentSpec("Customer", new Dictionary<string, string>(), null, []), new DocumentSpec("Person", new Dictionary<string, string>(), null, []),
            new OutputOptions(),
            [new MappingRule("r-p", "Person", RuleNode.Container, Children:
            [
                new MappingRule("r-n", "FullName", RuleNode.Element, Value: new PathExpr("First")),
                new MappingRule("r-l", "Location", RuleNode.Container, Children:
                [
                    new MappingRule("r-c", "CityName", RuleNode.Element, RuleStatus.Suggested, RuleOrigin.Ai, new PathExpr("City"), Confidence: 0.8),
                ]),
            ])],
            [], [], new UnmappedPaths([], []), []);
        return RuleTreeBuilder.Build(definition, person);
    }

    private static List<string> Names(IEnumerable<RuleTreeNode> nodes) =>
        [.. nodes.SelectMany(n => new[] { n.Schema!.Name }.Concat(Names(n.Children)))];

    [Test]
    public void TestApply_WhenAll_ReturnsTheTreeUnchanged()
    {
        // Arrange
        var tree = Tree();

        // Act / Assert
        Assert.That(RuleTreeFilter.Apply(tree, RuleFilter.All, None), Is.SameAs(tree));
    }

    [Test]
    public void TestApply_WhenUnmapped_KeepsTheUnmappedNodeAndTheNodesAboveIt()
    {
        // Arrange / Act
        var kept = RuleTreeFilter.Apply(Tree(), RuleFilter.Unmapped, None);

        // Assert: StreetAddress is the only node without a rule; Person and Location stay as its path.
        Assert.That(Names(kept), Is.EqualTo(new[] { "Person", "Location", "StreetAddress" }));
        Assert.That(RuleTreeFilter.Count(Tree(), RuleFilter.Unmapped, None), Is.EqualTo(1));
    }

    [Test]
    public void TestApply_WhenSuggested_KeepsOnlyTheNodeWithASuggestedRuleAndItsAncestors()
    {
        // Arrange / Act
        var kept = RuleTreeFilter.Apply(Tree(), RuleFilter.Suggested, None);

        // Assert
        Assert.That(Names(kept), Is.EqualTo(new[] { "Person", "Location", "CityName" }));
        Assert.That(RuleTreeFilter.Count(Tree(), RuleFilter.Suggested, None), Is.EqualTo(1));
    }

    [Test]
    public void TestApply_WhenWithDiagnostics_KeepsTheRulesTheValidatorNamed()
    {
        // Arrange
        var flagged = new HashSet<string> { "r-n" };

        // Act
        var kept = RuleTreeFilter.Apply(Tree(), RuleFilter.WithDiagnostics, flagged);

        // Assert
        Assert.That(Names(kept), Is.EqualTo(new[] { "Person", "FullName" }));
        Assert.That(RuleTreeFilter.Apply(Tree(), RuleFilter.WithDiagnostics, None), Is.Empty);
    }
}
