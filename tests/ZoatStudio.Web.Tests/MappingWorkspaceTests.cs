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
        Workspace(host).ValidationDelay = TimeSpan.FromMilliseconds(20);
        await state.CreateAsync(host.NewFolder(folder), "Customer integration", CancellationToken.None);
        await state.AddFileAsync(ProjectFileKind.Schema, "customer.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), false, CancellationToken.None);
        await state.AddFileAsync(ProjectFileKind.Schema, "person.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), false, CancellationToken.None);
        state.AddMapping("customer-to-person", "Customer to Person",
            new DocumentSpec("Customer", new Dictionary<string, string>(), "schemas/customer.xsd", []),
            new DocumentSpec("Person", new Dictionary<string, string>(), "schemas/person.xsd", []));
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-source]").Count > 0 && layout.FindAll("[data-target]").Count > 0 && !host.Context.Services.GetRequiredService<ZoatStudio.Web.Services.MappingWorkspace>().IsLoading, Wait);
        // The first background validation re-renders the page; let it finish so it cannot land between a test's Find and Click.
        UntilTrue(() => Workspace(host).ValidationRuns >= 1);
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
        // Each step finds its element and acts in one go on the renderer's thread, so a queued refresh cannot swap the element out.
        layout.InvokeAsync(() => Source(layout, sourcePath).DragStart(new DragEventArgs())).GetAwaiter().GetResult();
        layout.InvokeAsync(() => Target(layout, targetPath).DragOver(new DragEventArgs())).GetAwaiter().GetResult();
        layout.InvokeAsync(() => Target(layout, targetPath).Drop(new DragEventArgs())).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    private static void Pick(IRenderedComponent<MainLayout> layout, string field, string value)
    {
        layout.InvokeAsync(() => layout.Find($"[data-field='{field}']").Change(value)).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    private static void Click(IRenderedComponent<MainLayout> layout, string action)
    {
        layout.InvokeAsync(() => layout.Find($"[data-action='{action}']").Click()).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    private static void SelectRule(IRenderedComponent<MainLayout> layout, string id)
    {
        layout.InvokeAsync(() => layout.Find($"[data-rule='{id}']").Click()).GetAwaiter().GetResult();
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
        // Find and click on the renderer's own thread, so a queued refresh cannot replace the button in between.
        await layout.InvokeAsync(() => Target(layout, "/Person/FullName").QuerySelector("[data-add-rule]")!.Click());
        WebTestHost.Settle(layout);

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

    // ---- approve and reject ----------------------------------------------------------------------------------

    /// <summary>The Customer to Person fixture: r-city is suggested by the AI with confidence 0.88.</summary>
    private static async Task<IRenderedComponent<MainLayout>> WithSuggestion(WebTestHost host, double? confidence = null, TimeSpan? validationDelay = null)
    {
        Workspace(host).ValidationDelay = validationDelay ?? TimeSpan.FromMilliseconds(20);
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        host.State.SelectMapping("customer-to-person");
        if (confidence is { } c)
        {
            var definition = Definition(host);
            host.State.ReplaceDefinition(definition.Id, RuleReviewTestHelper.WithConfidence(definition, "r-city", c));
        }
        var layout = host.RenderInLayout<MappingWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-rule='r-city']").Count == 1 && !host.Context.Services.GetRequiredService<ZoatStudio.Web.Services.MappingWorkspace>().IsLoading, Wait);
        UntilTrue(() => Workspace(host).ValidationRuns >= 1);
        WebTestHost.Settle(layout);
        return layout;
    }

    private static void ClickAction(IRenderedComponent<MainLayout> layout, string action) => Click(layout, action);

    [Test]
    public async Task TestApprove_WhenTheRowButtonIsPressed_TheRuleIsApprovedItsBadgeChangesAndTheDocumentIsDirty()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);
        var before = layout.Find("[data-rule='r-city']").TextContent;
        Assert.That(host.State.IsDirty, Is.False);

        // Act
        ClickAction(layout, "approve:r-city");

        // Assert
        Assert.That(before, Does.Contain("suggested").And.Contain("0.88"));
        Assert.That(Rule(host, "r-city").Status, Is.EqualTo(RuleStatus.Approved));
        Assert.That(layout.Find("[data-rule='r-city']").TextContent, Does.Contain("approved").And.Contain("0.88"));
        Assert.That(layout.FindAll("[data-action='approve:r-city']"), Is.Empty, "an approved rule has no approve button");
        Assert.That(layout.FindAll("[data-action='reject:r-city']"), Has.Count.EqualTo(1));
        Assert.That(host.State.IsDirty, Is.True);
    }

    [Test]
    public async Task TestReject_WhenTheInspectorButtonIsPressed_TheRuleIsRejectedAndCanBeReopenedAsSuggested()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);
        SelectRule(layout, "r-city");
        Assert.That(layout.Find("[data-review] [data-status]").TextContent, Is.EqualTo("suggested"));
        Assert.That(layout.Find("[data-rationale]").TextContent, Does.Contain("same data"));

        // Act
        Click(layout, "reject");
        var rejected = (Rule(host, "r-city").Status, layout.Find("[data-review] [data-status]").TextContent, layout.FindAll("[data-review] [data-action='reject']").Count);
        Click(layout, "reopen");

        // Assert
        Assert.That(rejected, Is.EqualTo((RuleStatus.Rejected, "rejected", 0)));
        Assert.That(Rule(host, "r-city").Status, Is.EqualTo(RuleStatus.Suggested));
        Assert.That(Rule(host, "r-city").Origin, Is.EqualTo(RuleOrigin.Ai));
    }

    [Test]
    public async Task TestApproveAll_WhenNothingReachesTheThreshold_IsDisabled()
    {
        // Arrange / Act
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);

        // Assert: r-city is at 0.88
        Assert.That(layout.Find("[data-action='approve-all']").HasAttribute("disabled"), Is.True);
        Assert.That(layout.Find("[data-action='approve-all']").TextContent, Does.Contain("(0)"));
    }

    [Test]
    public async Task TestApproveAll_WhenASuggestionIsAtTheThreshold_ApprovesItAndLeavesTheRestAlone()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host, confidence: 0.9);
        Assert.That(layout.Find("[data-action='approve-all']").TextContent, Does.Contain("(1)"));
        var approvedBefore = ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Where(r => r.Status == RuleStatus.Approved).Select(r => r.Id).ToList();

        // Act
        Click(layout, "approve-all");

        // Assert
        Assert.That(Rule(host, "r-city").Status, Is.EqualTo(RuleStatus.Approved));
        Assert.That(ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Where(r => r.Status == RuleStatus.Approved).Select(r => r.Id), Is.EquivalentTo([.. approvedBefore, "r-city"]));
        Assert.That(layout.Find("[data-action='approve-all']").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task TestApproveAll_WhenARuleWasRejected_ItStaysRejected()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host, confidence: 0.99);
        ClickAction(layout, "reject:r-city");

        // Act
        var enabled = !layout.Find("[data-action='approve-all']").HasAttribute("disabled");

        // Assert
        Assert.That(enabled, Is.False);
        Assert.That(Rule(host, "r-city").Status, Is.EqualTo(RuleStatus.Rejected));
    }

    [Test]
    public async Task TestReview_WhenSavedAndReopened_KeepsTheStatuses()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);
        ClickAction(layout, "reject:r-city");

        // Act
        await host.State.SaveAsync(CancellationToken.None);
        await using var second = new WebTestHost();
        await second.State.OpenAsync(host.State.Project!.Folder, CancellationToken.None);

        // Assert
        Assert.That(ZoatStudio.Mapping.RuleIds.All(second.State.Project!.Mappings.Single().Definition.Rules).Single(r => r.Id == "r-city").Status, Is.EqualTo(RuleStatus.Rejected));
    }

    // ---- filters -----------------------------------------------------------------------------------------------

    private static IEnumerable<string?> VisibleTargets(IRenderedComponent<MainLayout> layout) =>
        layout.FindAll("[data-target]").Select(t => t.GetAttribute("data-target"));

    private static void Filter(IRenderedComponent<MainLayout> layout, string name)
    {
        layout.InvokeAsync(() => layout.Find($"[data-filter='{name}']").Click()).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    [Test]
    public async Task TestFilter_WhenUnmappedIsChosen_ShowsTheNodesWithoutRulesAndTheirAncestorsAndAllRestoresTheTree()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await EmptyMapping(host);
        Drag(layout, "/Customer/FirstName", "/Person/FullName");
        var all = VisibleTargets(layout).ToList();

        // Act
        Filter(layout, "unmapped");
        var unmapped = VisibleTargets(layout).ToList();
        var count = layout.Find("[data-filter='unmapped'] [data-count]").TextContent;
        Filter(layout, "all");

        // Assert: FullName now has a rule, Location and its two children do not; Person stays as the way down.
        Assert.That(unmapped, Is.EqualTo(new[] { "/Person/Location", "/Person/Location/StreetAddress", "/Person/Location/CityName" }.Prepend("/Person")));
        Assert.That(count, Is.EqualTo("3"));
        Assert.That(VisibleTargets(layout), Is.EqualTo(all));
    }

    [Test]
    public async Task TestFilter_WhenSuggestedIsChosen_ShowsOnlyTheSuggestedRuleAndFollowsAnApproval()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);

        // Act
        Filter(layout, "suggested");
        var before = VisibleTargets(layout).ToList();
        ClickAction(layout, "approve:r-city");
        var afterApproval = layout.FindAll("[data-target]").ToList();
        var message = layout.FindAll("[data-empty='no-matches']").Count;

        // Assert
        Assert.That(before.Last(), Is.EqualTo("/Person/Location/CityName"));
        Assert.That(before, Does.Not.Contain("/Person/FullName"));
        Assert.That(afterApproval, Is.Empty, "the approved rule no longer matches");
        Assert.That(message, Is.EqualTo(1));
    }

    [Test]
    public async Task TestFilter_WhenWithDiagnosticsIsChosen_ShowsTheRuleTheValidatorReportsOn()
    {
        // Arrange: break the path of r-street, so the validator reports it, and leave the other rules valid.
        await using var host = new WebTestHost();
        var layout = await WithSuggestion(host);
        Filter(layout, "withdiagnostics");
        var cleanCount = layout.FindAll("[data-target]").Count;
        host.State.ReplaceDefinition("customer-to-person", Definition(host) with
        {
            Rules = [.. Definition(host).Rules.Select(Break)],
        });
        WebTestHost.Settle(layout);

        // Act
        var shown = VisibleTargets(layout).ToList();

        // Assert
        Assert.That(cleanCount, Is.EqualTo(0));
        Assert.That(shown, Does.Contain("/Person/Location/StreetAddress"));
        Assert.That(shown, Does.Not.Contain("/Person/FullName"));
        Assert.That(layout.Find("[data-filter='withdiagnostics'] [data-count]").TextContent, Is.EqualTo("1"));

        static MappingRule Break(MappingRule rule) =>
            rule.Id == "r-street" ? rule with { Value = new PathExpr("NoSuchElement") }
            : rule with { Children = rule.Children?.Select(Break).ToList() };
    }

    // ---- background validation -------------------------------------------------------------------------------

    private static ZoatStudio.Web.Services.MappingWorkspace Workspace(WebTestHost host) =>
        host.Context.Services.GetRequiredService<ZoatStudio.Web.Services.MappingWorkspace>();

    private static async Task<IRenderedComponent<MainLayout>> WithValidationDelay(WebTestHost host, TimeSpan delay)
    {
        return await WithSuggestion(host, validationDelay: delay);
    }

    /// <summary>Polls, because a background run that finds nothing new causes no render for WaitForState to react to.</summary>
    private static void UntilTrue(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) { Thread.Sleep(20); }
        Assert.That(condition(), Is.True, "the condition did not become true within 10 s");
    }

    private static int DiagnosticRows(IRenderedComponent<MainLayout> layout) => layout.FindAll("section.diagnostics tr.diagnostic-row").Count;

    [Test]
    public async Task TestValidation_WhenARulePathIsBroken_TheDiagnosticAppearsOnItsOwnClickSelectsTheRuleAndFixingItClearsIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithValidationDelay(host, TimeSpan.FromMilliseconds(50));
        UntilTrue(() => Workspace(host).ValidationRuns >= 1);
        Assert.That(DiagnosticRows(layout), Is.EqualTo(0), "the fixture is valid");
        SelectRule(layout, "r-street");

        // Act
        Pick(layout, "value.path", "NoSuchElement");
        layout.WaitForState(() => DiagnosticRows(layout) > 0, Wait);
        var shown = layout.Find("section.diagnostics").TextContent;
        SelectRule(layout, "r-fullname");
        layout.Find("section.diagnostics tr.diagnostic-row").Click();
        WebTestHost.Settle(layout);
        var selected = layout.Find("[data-rule-id]").TextContent;
        Pick(layout, "value.path", "Street");
        layout.WaitForState(() => DiagnosticRows(layout) == 0, Wait);

        // Assert
        Assert.That(shown, Does.Contain("r-street"));
        Assert.That(selected, Is.EqualTo("r-street"), "clicking the diagnostic selected the rule it is about");
        Assert.That(DiagnosticRows(layout), Is.EqualTo(0));
    }

    [Test]
    public async Task TestValidation_WhenEditsComeInABurst_WaitsForThePauseAndValidatesOnce()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithValidationDelay(host, TimeSpan.FromMilliseconds(400));
        UntilTrue(() => Workspace(host).ValidationRuns >= 1);
        var runsBefore = Workspace(host).ValidationRuns;

        // Act: three edits in a row, the last one leaves a broken path.
        Workspace(host).Update("r-street", r => r with { Notes = "a" });
        Workspace(host).Update("r-street", r => r with { Notes = "b" });
        Workspace(host).Update("r-street", r => r with { Value = new PathExpr("NoSuchElement") });
        var immediately = DiagnosticRows(layout);
        layout.WaitForState(() => DiagnosticRows(layout) > 0, Wait);
        Thread.Sleep(600);

        // Assert
        Assert.That(immediately, Is.EqualTo(0), "nothing is validated until the edits pause");
        Assert.That(Workspace(host).ValidationRuns - runsBefore, Is.EqualTo(1));
    }

    [Test]
    public async Task TestValidation_WhenAnActionReportedSomethingAndAnEditFollows_BothAreShown()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await WithValidationDelay(host, TimeSpan.FromMilliseconds(50));
        UntilTrue(() => Workspace(host).ValidationRuns >= 1);
        host.State.Report([new ZoatStudio.Core.Diagnostics.Diagnostic(ZoatStudio.Core.Diagnostics.Severity.Warning, "ZS9999", "from an action")]);

        // Act
        Workspace(host).Update("r-street", r => r with { Value = new PathExpr("NoSuchElement") });
        layout.WaitForState(() => DiagnosticRows(layout) >= 2, Wait);

        // Assert
        var text = layout.Find("section.diagnostics").TextContent;
        Assert.That(text, Does.Contain("from an action").And.Contain("r-street"));
    }

    // ---- Analyze with AI -------------------------------------------------------------------------------------

    private static void PressAnalyze(IRenderedComponent<MainLayout> layout) =>
        layout.InvokeAsync(() => layout.Find("button[data-command='analyze']").Click()).GetAwaiter().GetResult();

    private static void WaitUntilIdle(WebTestHost host) => UntilTrue(() => host.State.Busy is null);

    [Test]
    public async Task TestAnalyze_WhenTheModelAnswers_StoresSuggestedRulesUnsavedAndShowsASummary()
    {
        // Arrange
        await using var host = new WebTestHost();
        var fake = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        host.UseAiClient(fake);
        var layout = await EmptyMapping(host);

        // Act
        PressAnalyze(layout);
        UntilTrue(() => Workspace(host).AiSummary is not null && host.State.Busy is null);
        layout.WaitForState(() => layout.FindAll("[data-ai-summary]").Count == 1 && layout.FindAll("[data-busy]").Count == 0, Wait);
        WebTestHost.Settle(layout);

        // Assert
        var suggested = ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Where(r => r.Status == RuleStatus.Suggested && r.Origin == RuleOrigin.Ai).ToList();
        Assert.That(fake.Requests, Has.Count.EqualTo(1));
        Assert.That(suggested, Is.Not.Empty);
        Assert.That(suggested.All(r => r.Confidence is not null), Is.True);
        Assert.That(host.State.IsDirty, Is.True, "suggestions are an edit; they reach disk only when saved");
        Assert.That(layout.Find("[data-ai-summary]").TextContent, Does.Contain($"{suggested.Count} suggested rule(s)"));
        Assert.That(layout.Find("[data-filter='suggested'] [data-count]").TextContent, Is.EqualTo(suggested.Count.ToString()), "the Suggested filter counts them");
        Assert.That(layout.FindAll("[data-busy]"), Is.Empty);
    }

    [Test]
    public async Task TestAnalyze_WhenSharingIsOffOrOn_SampleValuesReachTheModelOnlyWhenShared()
    {
        // Arrange
        await using var host = new WebTestHost();
        var unshared = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        host.UseAiClient(unshared);
        var layout = await WithSuggestion(host);
        layout.Find("[data-field='ai.share']").Change(false);
        WebTestHost.Settle(layout);

        // Act
        PressAnalyze(layout);
        UntilTrue(() => Workspace(host).AiSummary is not null && host.State.Busy is null);
        var sent = string.Join("\n", unshared.Requests.SelectMany(r => r).Select(m => m.Text));

        // Assert
        Assert.That(sent, Does.Not.Contain("Greenville").And.Not.Contain("John"));
    }

    [Test]
    public async Task TestAnalyze_WhenSharingIsOn_SampleValuesAreSentAndApprovedRulesSurvive()
    {
        // Arrange
        await using var host = new WebTestHost();
        var shared = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        host.UseAiClient(shared);
        var layout = await WithSuggestion(host);
        var approvedBefore = ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Where(r => r.Status == RuleStatus.Approved).Select(r => (r.Id, Json(r.Value))).ToList();

        // Act
        PressAnalyze(layout);
        UntilTrue(() => Workspace(host).AiSummary is not null && host.State.Busy is null);
        var sent = string.Join("\n", shared.Requests.SelectMany(r => r).Select(m => m.Text));

        // Assert
        Assert.That(sent, Does.Contain("Greenville"));
        var approvedAfter = ZoatStudio.Mapping.RuleIds.All(Definition(host).Rules).Where(r => r.Status == RuleStatus.Approved).Select(r => (r.Id, Json(r.Value))).ToList();
        Assert.That(approvedAfter, Is.SupersetOf(approvedBefore));
    }

    [Test]
    public async Task TestAnalyze_WhileTheModelWorks_ShowsProgressAndCancelStopsItWithoutChangingTheMapping()
    {
        // Arrange
        await using var host = new WebTestHost();
        var gate = new GateChatClient("{}");
        host.UseAiClient(gate);
        var layout = await EmptyMapping(host);
        var before = Definition(host);

        // Act
        PressAnalyze(layout);
        await gate.Started.WaitAsync(TimeSpan.FromSeconds(10));
        WebTestHost.Settle(layout);
        var busyText = layout.Find("[data-busy]").TextContent;
        var analyzeDisabled = layout.Find("button[data-command='analyze']").HasAttribute("disabled");
        layout.Find("button[data-command='cancel']").Click();
        WaitUntilIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(busyText, Does.Contain("Analyzing with AI"));
        Assert.That(analyzeDisabled, Is.True);
        Assert.That(Definition(host), Is.SameAs(before));
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2051"));
        Assert.That(layout.FindAll("[data-busy]"), Is.Empty);
    }

    [Test]
    public async Task TestAnalyze_WhenTheMappingIsEditedWhileTheModelWorks_TheSuggestionsAreDiscardedWithZS2060()
    {
        // Arrange
        await using var host = new WebTestHost();
        var gate = new GateChatClient(Fixtures.Read("ai", "customer-to-person.valid.json"));
        host.UseAiClient(gate);
        var layout = await EmptyMapping(host);

        // Act
        PressAnalyze(layout);
        await gate.Started.WaitAsync(TimeSpan.FromSeconds(10));
        Workspace(host).Update("r-root", r => r with { Notes = "my edit" });
        gate.Release();
        WaitUntilIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(Rule(host, "r-root").Notes, Is.EqualTo("my edit"));
        Assert.That(Definition(host).Rules.Single().Children ?? [], Is.Empty, "nothing from the model was applied");
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2060"));
    }

    [Test]
    public async Task TestAnalyze_WhenTheClientCannotBeCreated_ShowsZS5021AndSendsNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        host.UseAiClientFailure("No API key: set the environment variable ZOATSTUDIO_OPENAI_KEY.");
        var layout = await EmptyMapping(host);
        var before = Definition(host);

        // Act
        PressAnalyze(layout);
        WaitUntilIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS5021").And.Contain("ZOATSTUDIO_OPENAI_KEY"));
        Assert.That(Definition(host), Is.SameAs(before));
    }

    [Test]
    public async Task TestAnalyze_WhenTheProfileIsRemote_WarnsWhereTheDataGoesAndLocalOllamaDoesNot()
    {
        // Arrange: settings.json makes the OpenAI profile the default.
        await using var host = new WebTestHost();
        File.WriteAllText(host.SettingsFile, "{ \"ai\": { \"defaultProfile\": \"openai\" } }");
        host.UseAiClient(FakeChatClient.FromFixtures("customer-to-person.valid.json"));
        var remote = await EmptyMapping(host);
        var remoteWarning = remote.FindAll("[data-hint='ai-remote']").Select(e => e.TextContent).ToList();
        var target = remote.Find("[data-ai-target]").TextContent;

        await using var local = new WebTestHost();
        local.UseAiClient(FakeChatClient.FromFixtures("customer-to-person.valid.json"));
        var localLayout = await EmptyMapping(local);

        // Assert
        Assert.That(target, Does.Contain("openai"));
        Assert.That(remoteWarning, Has.Count.EqualTo(1));
        Assert.That(remoteWarning[0], Does.Contain("outside this computer").And.Contain("sample values"));
        Assert.That(localLayout.FindAll("[data-hint='ai-remote']"), Is.Empty);
    }

    [Test]
    public async Task TestAnalyze_WhenNoMappingIsLoaded_TheButtonIsDisabled()
    {
        // Arrange
        await using var host = new WebTestHost();
        host.UseAiClient(FakeChatClient.FromFixtures("customer-to-person.valid.json"));

        // Act
        var layout = host.RenderInLayout<MappingWorkspacePage>();

        // Assert
        Assert.That(layout.Find("button[data-command='analyze']").HasAttribute("disabled"), Is.True);
    }
}

/// <summary>Test-only helper to set a confidence on a rule in a definition.</summary>
internal static class RuleReviewTestHelper
{
    public static MappingDefinition WithConfidence(MappingDefinition definition, string ruleId, double confidence)
    {
        MappingRule Visit(MappingRule rule)
        {
            var updated = rule.Id == ruleId ? rule with { Confidence = confidence } : rule;
            return updated.Children is { } children ? updated with { Children = [.. children.Select(Visit)] } : updated;
        }
        return definition with { Rules = [.. definition.Rules.Select(Visit)] };
    }
}
