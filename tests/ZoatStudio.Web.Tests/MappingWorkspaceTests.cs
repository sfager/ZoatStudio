using AngleSharp.Dom;
using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Web.Components.Layout;
using ZoatStudio.Web.Components.Workspaces;
using ZoatStudio.Web.Services;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class MappingWorkspaceTests
{
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>A new project holding the Customer and Person schemas and one empty mapping, with the Mapping page rendered.</summary>
    private static async Task<IRenderedComponent<MainLayout>> EmptyMapping(WebTestHost host, string folder = "p")
    {
        var state = host.State;
        await state.CreateAsync(host.NewFolder(folder), "Customer integration", CancellationToken.None);
        await state.AddFileAsync(ProjectFileKind.Schema, "customer.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), false, CancellationToken.None);
        await state.AddFileAsync(ProjectFileKind.Schema, "person.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), false, CancellationToken.None);
        state.AddMapping("customer-to-person", "Customer to Person",
            new DocumentSpec("Customer", new Dictionary<string, string>(), "schemas/customer.xsd", []),
            new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0 && layout.FindAll("[data-target]").Count > 0 && !host.Context.Services.GetRequiredService<ZoatStudio.Web.Services.MappingWorkspace>().IsLoading, Wait);
        WebTestHost.Settle(layout);
        return layout;
    }

    private static MappingDefinition Definition(WebTestHost host) => host.State.CurrentMapping!.Definition;

    /// <summary>Compares two values by their JSON, because the records hold lists and lists compare by reference.</summary>
    private static string Json(ValueExpr? value) => System.Text.Json.JsonSerializer.Serialize(value, MappingJson.Options);

    private static void AssertValue(WebTestHost host, string ruleId, ValueExpr expected) =>
        Assert.That(Json(Rule(host, ruleId).Value), Is.EqualTo(Json(expected)));

    private static MappingRule Rule(WebTestHost host, string id) => ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Single(r => r.Id == id);

    private static IElement Source(IRenderedComponent<MainLayout> layout, string path) => layout.Find($"[data-source='{path}']");

    private static IElement Target(IRenderedComponent<MainLayout> layout, string path) => layout.Find($"[data-target='{path}']");

    private static void Drag(IRenderedComponent<MainLayout> layout, string sourcePath, string targetPath)
    {
        Source(layout, sourcePath).DragStart(new DragEventArgs());
        Target(layout, targetPath).DragOver(new DragEventArgs());
        Target(layout, targetPath).Drop(new DragEventArgs());
        WebTestHost.Settle(layout);
    }

    private static void Pick(IRenderedComponent<MainLayout> layout, string field, string value)
    {
        layout.Find($"[data-field='{field}']").Change(value);
        WebTestHost.Settle(layout);
    }

    private static void Click(IRenderedComponent<MainLayout> layout, string action)
    {
        layout.Find($"[data-action='{action}']").Click();
        WebTestHost.Settle(layout);
    }

    private static void SelectRule(IRenderedComponent<MainLayout> layout, string id)
    {
        layout.Find($"[data-rule='{id}']").Click();
        WebTestHost.Settle(layout);
    }

    // ---- trees and drop --------------------------------------------------------------------------------------

    [Test]
    public async Task TestRuleTree_WhenNothingIsMapped_ShowsEveryTargetNodeAsAnUnmappedDropTarget()
    {
        // Arrange / Act
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);

        // Assert
        var targets = layout.FindAll("[data-target]");
        Assert.That(targets.Select(t => t.GetAttribute("data-target")),
            Is.EqualTo(new[] { "/Person", "/Person/FullName", "/Person/Location", "/Person/Location/StreetAddress", "/Person/Location/CityName" }));
        // A new mapping starts with only its root rule; every other target node is an unmapped drop target.
        Assert.That(targets.Where(t => t.GetAttribute("data-mapped") == "true").Select(t => t.GetAttribute("data-target")), Is.EqualTo(new[] { "/Person" }));
        Assert.That(layout.FindAll("[data-source]").Select(s => s.GetAttribute("data-source")), Does.Contain("/Customer/Address/City"));
    }

    [Test]
    public async Task TestDrop_WhenASourceNodeIsDraggedOntoATargetNode_CreatesTheRuleAndSelectsIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);

        // Act
        Drag(layout, "/Customer/FirstName", "/Person/FullName");

        // Assert
        var rule = Rule(host, "r-person-fullname");
        Assert.That((rule.Node, rule.Value, rule.Status, rule.Origin), Is.EqualTo((RuleNode.Element, (ValueExpr?)new PathExpr("FirstName"), RuleStatus.Approved, RuleOrigin.User)));
        Assert.That(host.State.SelectedRuleId, Is.EqualTo("r-person-fullname"));
        Assert.That(host.State.IsDirty, Is.True);
        Assert.That(layout.Find("[data-rule='r-person-fullname']").TextContent, Does.Contain("FirstName"));
        Assert.That(layout.Find("[data-rule-id]").TextContent, Is.EqualTo("r-person-fullname"), "the inspector opened on the new rule");
    }

    [Test]
    public async Task TestDrop_WhenSelectingASourceAndATargetAndPressingMap_DoesTheSameWithoutDragging()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        Assert.That(layout.Find("[data-action='map-selected']").HasAttribute("disabled"), Is.True);

        // Act
        Source(layout, "/Customer/LastName").Click();
        Target(layout, "/Person/FullName").Click();
        Click(layout, "map-selected");

        // Assert
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new PathExpr("LastName")));
    }

    [Test]
    public async Task TestDrop_WhenTheDropIsRefused_ShowsTheReasonInTheDiagnosticsPanelAndChangesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);

        // Act: a repeating source node onto a single target
        Drag(layout, "/Customer/Orders/Order", "/Person/FullName");

        // Assert
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2055"));
        Assert.That(Definition(host).Rules.Single().Children, Is.Empty);
    }

    [Test]
    public async Task TestDrop_WhenNothingIsBeingDragged_DoesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);

        // Act
        Target(layout, "/Person/FullName").Drop(new DragEventArgs());

        // Assert
        Assert.That(Definition(host).Rules.Single().Children, Is.Empty);
    }

    [Test]
    public async Task TestAddRule_WhenPlusRuleIsClickedOnAnUnmappedTarget_AddsAConstantRule()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);

        // Act
        Target(layout, "/Person/FullName").QuerySelector("[data-add-rule]")!.Click();

        // Assert
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new ConstExpr("")));
    }

    [Test]
    public async Task TestRuleTree_WhenARuleTargetsANodeThatIsNotInTheSchema_ShowsItSoItCanBeSelectedAndDeleted()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        Drag(layout, "/Customer/FirstName", "/Person/FullName");
        host.State.ReplaceDefinition("customer-to-person", Definition(host) with
        {
            Rules = [Definition(host).Rules.Single() with { Children = [.. Definition(host).Rules.Single().Children!, new MappingRule("r-ghost", "Ghost", RuleNode.Element, Value: new PathExpr("x"))] }],
        });

        // Act
        layout.WaitForState(() => layout.FindAll("[data-rule='r-ghost']").Count == 1, Wait);
        SelectRule(layout, "r-ghost");
        var orphanText = layout.Find(".orphan").TextContent;
        Click(layout, "delete-rule");

        // Assert
        Assert.That(orphanText, Does.Contain("not in the target schema"));
        Assert.That(ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Select(r => r.Id), Does.Not.Contain("r-ghost"));
    }

    [Test]
    public async Task TestExplorer_WhenAMappingIsClicked_OpensTheMappingWorkspace()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        await host.State.SaveAsync(CancellationToken.None);
        layout.WaitForState(() => layout.FindAll("[data-path='mappings/customer-to-person.mapping.json']").Count == 1, Wait);

        // Act
        layout.Find("[data-path='mappings/customer-to-person.mapping.json']").Click();

        // Assert
        Assert.That(host.Context.Services.GetRequiredService<NavigationManager>().Uri, Does.EndWith("/mapping"));
        Assert.That(layout.Find(".workspace-tabs").TextContent, Does.Contain("Mapping"));
    }

    [Test]
    public async Task TestMappingPage_WhenNoMappingExists_ExplainsWhatToDo()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);

        // Act
        var layout = host.RenderInLayout<MappingWorkspacePage>();

        // Assert
        Assert.That(layout.Find("[data-empty='no-mapping']").TextContent, Does.Contain("no mapping"));
    }

    [Test]
    public async Task TestSourceTree_WhenTheSchemaHasMoreThanAThousandNodes_StartsCollapsedAndRendersChildrenOnDemand()
    {
        // Arrange
        await using var host = new WebTestHost();
        var elements = string.Concat(Enumerable.Range(0, 1100).Select(i => $"<xs:element name=\"F{i}\" type=\"xs:string\"/>"));
        var big = $"""<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="Big"><xs:complexType><xs:sequence>{elements}</xs:sequence></xs:complexType></xs:element></xs:schema>""";
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "big.xsd", big, false, CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "person.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), false, CancellationToken.None);
        host.State.AddMapping("m", "M", new DocumentSpec("Big", new Dictionary<string, string>(), "schemas/big.xsd", []), new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));

        // Act
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0, Wait);
        var collapsed = layout.FindAll("[data-source]").Count;
        layout.Find("[data-source='/Big'] [data-toggle]").Click();

        // Assert
        Assert.That(collapsed, Is.EqualTo(1));
        layout.WaitForState(() => layout.FindAll("[data-source]").Count == 1101, Wait);
        Assert.That(layout.FindAll("[data-source]").Count, Is.EqualTo(1101));
    }

    [Test]
    public async Task TestDocumentsPanel_WhenAMappingHasNoDocuments_ShowsTheReasonAndPickingFilesRepairsIt()
    {
        // Arrange: a mapping as an older version of the form could create it, with a root but no schema and no sample.
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "customer.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), false, CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "person.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), false, CancellationToken.None);
        host.State.AddMapping("m", "M", new DocumentSpec("Customer", new Dictionary<string, string>(), "schemas/customer.xsd", []), new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));
        host.State.ReplaceDefinition("m", Definition(host) with { Source = Definition(host).Source with { SchemaRef = null }, Target = Definition(host).Target with { SchemaRef = null } });

        // Act
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-empty='no-models']").Count == 1, Wait);
        var shown = layout.Find("section.diagnostics").TextContent;
        layout.Find("[data-field='source.schema']").Change("schemas/customer.xsd");
        layout.Find("[data-field='target.schema']").Change("schemas/person.xsd");
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0 && layout.FindAll("[data-target]").Count > 0, Wait);

        // Assert
        Assert.That(shown, Does.Contain("ZS1010"));
        Assert.That(Definition(host).Source.SchemaRef, Is.EqualTo("schemas/customer.xsd"));
        Assert.That(layout.FindAll("[data-empty='no-models']"), Is.Empty);
    }

    // ---- inspector forms -------------------------------------------------------------------------------------

    private static async Task<IRenderedComponent<MainLayout>> WithFullNameRule(WebTestHost host)
    {
        var layout = await EmptyMapping(host);
        Drag(layout, "/Customer/FirstName", "/Person/FullName");
        return layout;
    }

    [Test]
    public async Task TestInspector_WhenTheDirectPathIsEdited_StoresIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.path", "LastName");

        // Assert
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new PathExpr("LastName")));
    }

    [Test]
    public async Task TestInspector_WhenKindIsConstant_StoresTheText()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.kind", "const");
        Pick(layout, "value.value", "N/A");

        // Assert
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new ConstExpr("N/A")));
    }

    [Test]
    public async Task TestInspector_WhenKindIsParameter_OffersOnlyDeclaredParametersAndStoresTheChoice()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);
        var withoutParameters = layout.Find("[data-field='value.kind'] option[value='param']").HasAttribute("disabled");
        var hint = layout.Find("[data-hint='value.declare']").TextContent;

        // Act: declare two parameters, then use the second
        Click(layout, "param.add");
        Click(layout, "param.add");
        Pick(layout, "param[1].name", "region");
        Pick(layout, "value.kind", "param");
        Pick(layout, "value.name", "region");

        // Assert
        Assert.That(withoutParameters, Is.True);
        Assert.That(hint, Does.Contain("No stylesheet parameters"));
        Assert.That(Definition(host).Parameters.Select(p => p.Name), Is.EqualTo(new[] { "param", "region" }));
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new ParamExpr("region")));
    }

    [Test]
    public async Task TestInspector_WhenKindIsConcat_EditsSeparatorSkipEmptyAndParts()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.kind", "concat");
        Pick(layout, "value.separator", " ");
        layout.Find("[data-field='value.skipEmpty']").Change(true);
        Click(layout, "value.parts.add");
        Pick(layout, "value.parts[0].path", "FirstName");
        Pick(layout, "value.parts[1].path", "LastName");

        // Assert
        AssertValue(host, "r-person-fullname", new ConcatExpr([new PathExpr("FirstName"), new PathExpr("LastName")], " ", true));

        // Act: remove the first part
        Click(layout, "value.parts[0].remove");
        AssertValue(host, "r-person-fullname", new ConcatExpr([new PathExpr("LastName")], " ", true));
        Assert.That(layout.Find("[data-action='value.parts[0].remove']").HasAttribute("disabled"), Is.True, "the last part cannot be removed");
    }

    [Test]
    public async Task TestInspector_WhenKindIsFunction_PicksTheNameAndEditsItsArguments()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.kind", "func");
        var firstFunction = Rule(host, "r-person-fullname").Value;
        Pick(layout, "value.name", "replace");
        Pick(layout, "value.args[1].value", "-");
        Pick(layout, "value.args[2].value", "_");

        // Assert
        Assert.That(Json(firstFunction), Is.EqualTo(Json(new FuncExpr("upper", [new PathExpr("FirstName")]))), "the old path was kept as the first argument");
        AssertValue(host, "r-person-fullname", new FuncExpr("replace", [new PathExpr("FirstName"), new ConstExpr("-"), new ConstExpr("_")]));
        Assert.That(layout.Find("[data-action='value.args.add']").HasAttribute("disabled"), Is.True, "replace takes exactly three arguments");
    }

    [Test]
    public async Task TestInspector_WhenKindIsLookup_PicksATableEditsTheKeyAndTheDefault()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);
        Click(layout, "table.add");
        Pick(layout, "table[0].name", "countries");
        Pick(layout, "table[0].entries", "US=USA\nDE=Germany");

        // Act
        Pick(layout, "value.kind", "lookup");
        Pick(layout, "value.key.path", "Address/Country");
        Pick(layout, "value.default", "unknown");

        // Assert
        Assert.That(Definition(host).LookupTables.Single().Entries, Is.EqualTo(new Dictionary<string, string> { ["US"] = "USA", ["DE"] = "Germany" }));
        AssertValue(host, "r-person-fullname", new LookupExpr("countries", new PathExpr("Address/Country"), "unknown"));
    }

    [Test]
    public async Task TestInspector_WhenKindIsConditional_EditsBranchesAndOtherwise()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.kind", "choose");
        Pick(layout, "value.when[0].test", "FirstName = 'A'");
        Pick(layout, "value.when[0].value.kind", "const");
        Pick(layout, "value.when[0].value.value", "alpha");
        layout.Find("[data-field='value.hasOtherwise']").Change(true);
        Pick(layout, "value.otherwise.kind", "const");
        Pick(layout, "value.otherwise.value", "other");

        // Assert
        AssertValue(host, "r-person-fullname", new ChooseExpr([new WhenBranch("FirstName = 'A'", new ConstExpr("alpha"))], new ConstExpr("other")));
    }

    [Test]
    public async Task TestInspector_WhenKindIsRawXPath_StoresTheExpressionAndKeepsThePathAsAStart()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Pick(layout, "value.kind", "xpath");
        var start = Rule(host, "r-person-fullname").Value;
        Pick(layout, "value.expression", "concat(FirstName, '!')");

        // Assert
        Assert.That(Json(start), Is.EqualTo(Json(new XPathExpr("FirstName"))));
        Assert.That(Rule(host, "r-person-fullname").Value, Is.EqualTo(new XPathExpr("concat(FirstName, '!')")));
    }

    [Test]
    public async Task TestInspector_WhenContextEmitWhenAndNotesAreEdited_StoresThemAndClearsThemWhenEmptied()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        Drag(layout, "/Customer/Address", "/Person/Location");

        // Act
        Pick(layout, "context", "Address[1]");
        Pick(layout, "emitWhen", "Address");
        layout.Find("[data-field='notes']").Change("check with the business");
        var set = Rule(host, "r-person-location");
        Pick(layout, "context", "");
        Pick(layout, "emitWhen", "");

        // Assert
        Assert.That((set.Context, set.EmitWhen, set.Notes), Is.EqualTo(("Address[1]", "Address", "check with the business")));
        var cleared = Rule(host, "r-person-location");
        Assert.That((cleared.Context, cleared.EmitWhen, cleared.Notes), Is.EqualTo(((string?)null, (string?)null, "check with the business")));
    }

    [Test]
    public async Task TestInspector_WhenARepeatRuleIsEdited_StoresForEachAndSortKeys()
    {
        // Arrange: the Order list has no repeating target in Person, so use a scenario with one.
        await using var host = new WebTestHost();
        var scenario = Fixtures.Path("scenarios", "repeating-collection");
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "source.xsd", File.ReadAllText(Path.Combine(scenario, "source.xsd")), false, CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "target.xsd", File.ReadAllText(Path.Combine(scenario, "target.xsd")), false, CancellationToken.None);
        host.State.AddMapping("m", "M", new DocumentSpec("Library", new Dictionary<string, string>(), "schemas/source.xsd", []), new DocumentSpec("Catalog", new Dictionary<string, string>(), "schemas/target.xsd", []));
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0, Wait);

        // Act
        Drag(layout, "/Library/Book", "/Catalog/Item");
        var made = Rule(host, "r-catalog-item");
        Pick(layout, "forEach", "Book[position() < 3]");
        Click(layout, "sort.add");
        Pick(layout, "sort[0].by", "Title");
        Pick(layout, "sort[0].order", "desc");
        Pick(layout, "sort[0].dataType", "number");
        Click(layout, "sort.add");
        Click(layout, "sort[1].remove");

        // Assert
        Assert.That((made.Node, made.ForEach), Is.EqualTo((RuleNode.Repeat, "Book")));
        var rule = Rule(host, "r-catalog-item");
        Assert.That(rule.ForEach, Is.EqualTo("Book[position() < 3]"));
        Assert.That(rule.Sort, Is.EqualTo(new[] { new SortKey("Title", SortOrder.Desc, SortDataType.Number) }));
    }

    [Test]
    public async Task TestInspector_WhenTheTargetRepeatsAndHoldsAValue_OffersElementAndRepeatAndKeepsTheRuleValidWhenSwitching()
    {
        // Arrange: Catalog/Item/Authors/Author is a repeating simple element, so both node types fit it.
        await using var host = new WebTestHost();
        var scenario = Fixtures.Path("scenarios", "repeating-collection");
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "source.xsd", File.ReadAllText(Path.Combine(scenario, "source.xsd")), false, CancellationToken.None);
        await host.State.AddFileAsync(ProjectFileKind.Schema, "target.xsd", File.ReadAllText(Path.Combine(scenario, "target.xsd")), false, CancellationToken.None);
        host.State.AddMapping("m", "M", new DocumentSpec("Library", new Dictionary<string, string>(), "schemas/source.xsd", []), new DocumentSpec("Catalog", new Dictionary<string, string>(), "schemas/target.xsd", []));
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0, Wait);
        Drag(layout, "/Library/Book/Author", "/Catalog/Item/Authors/Author");
        var offered = layout.Find("[data-field='node']").QuerySelectorAll("option").Select(o => o.GetAttribute("value")).ToList();
        var store = host.Context.Services.GetRequiredService<ZoatStudio.Projects.ProjectStore>();

        // Act
        Pick(layout, "node", "element");
        var asElement = Rule(host, "r-catalog-item-authors-author");
        var violationsAsElement = store.CheckBeforeSave(host.State.Project!);
        Pick(layout, "node", "repeat");
        var violationsAsRepeat = store.CheckBeforeSave(host.State.Project!);

        // Assert
        Assert.That(offered, Is.EqualTo(new[] { "element", "repeat" }).Or.EqualTo(new[] { "repeat", "element" }));
        Assert.That((asElement.Node, asElement.ForEach, asElement.Children), Is.EqualTo((RuleNode.Element, (string?)null, (IReadOnlyList<MappingRule>?)null)));
        Assert.That(violationsAsElement, Is.Empty);
        Assert.That(violationsAsRepeat, Is.Empty);
        Assert.That(Rule(host, "r-catalog-item-authors-author").ForEach, Is.Not.Empty);
    }

    [Test]
    public async Task TestInspector_WhenTheTargetIsASingleLeaf_OffersOnlyTheElementType()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        var offered = layout.Find("[data-field='node']").QuerySelectorAll("option").Select(o => o.GetAttribute("value")).ToList();

        // Assert
        Assert.That(offered, Is.EqualTo(new[] { "element" }));
    }

    [Test]
    public async Task TestInspector_WhenDeleteIsPressed_RemovesTheRuleAndClearsTheSelection()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);

        // Act
        Click(layout, "delete-rule");

        // Assert
        Assert.That(ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Select(r => r.Id), Is.EqualTo(new[] { "r-root" }));
        Assert.That(host.State.SelectedRuleId, Is.Null);
        Assert.That(layout.Find("[data-empty='no-rule']"), Is.Not.Null);
    }

    // ---- the done-when ---------------------------------------------------------------------------------------

    [Test]
    public async Task TestDoneWhen_WhenCustomerToPersonIsBuiltFromEmptyInTheUi_SavesReopensAndPassesTheProjectTest()
    {
        // Arrange: a new project with the two schemas and the project's test case; no JSON is edited anywhere below.
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        var testFolder = Path.Combine(host.NewFolder("p"), "tests", "customer-to-person");
        Directory.CreateDirectory(testFolder);
        foreach (var file in Directory.GetFiles(Fixtures.Path("projects", "customer-integration", "tests", "customer-to-person")))
        {
            File.Copy(file, Path.Combine(testFolder, Path.GetFileName(file)));
        }

        // Act: FullName = FirstName + " " + LastName
        Drag(layout, "/Customer/FirstName", "/Person/FullName");
        Pick(layout, "value.kind", "concat");
        Pick(layout, "value.separator", " ");
        Click(layout, "value.parts.add");
        Pick(layout, "value.parts[1].path", "LastName");
        // Location from Address, emitted only when there is an address, with the street inside it
        Drag(layout, "/Customer/Address", "/Person/Location");
        Pick(layout, "emitWhen", "Address");
        Drag(layout, "/Customer/Address/Street", "/Person/Location/StreetAddress");
        layout.Find("button[data-command='save']").Click();
        layout.WaitForState(() => !host.State.IsDirty, Wait);
        await host.State.OpenAsync(host.NewFolder("p"), CancellationToken.None);
        await host.State.RunTestsAsync(CancellationToken.None);

        // Assert
        Assert.That(host.State.Diagnostics.Where(d => d.Severity == Core.Diagnostics.Severity.Error), Is.Empty, string.Join("; ", host.State.Diagnostics.Select(d => d.Message)));
        Assert.That(host.State.TestOutput, Is.EqualTo(new[] { "PASS customer-to-person/case-01" }));
    }

    [Test]
    public async Task TestSave_WhenAnInspectorEditMakesTheMappingSchemaInvalid_IsRefusedAndNothingIsWritten()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithFullNameRule(host);
        await host.State.SaveAsync(CancellationToken.None);
        var file = Path.Combine(host.NewFolder("p"), "mappings", "customer-to-person.mapping.json");
        var before = await File.ReadAllTextAsync(file);
        Pick(layout, "value.path", "");   // an empty path is not allowed by the mapping schema

        // Act
        layout.Find("button[data-command='save']").Click();
        layout.WaitForState(() => host.State.Diagnostics.Any(d => d.Code == "ZS2053"), Wait);

        // Assert
        Assert.That(host.State.IsDirty, Is.True);
        Assert.That(await File.ReadAllTextAsync(file), Is.EqualTo(before));
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("Nothing was saved"));
    }
}
