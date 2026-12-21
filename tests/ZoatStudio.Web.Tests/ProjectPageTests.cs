using Bunit;
using MudBlazor;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Web.Components.Documents;
using ZoatStudio.Web.Components.Pages;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class ProjectPageTests
{
    private static void Type(IRenderedComponent<ZoatStudio.Web.Components.Layout.MainLayout> layout, string label, string value)
    {
        layout.FindComponents<MudTextField<string>>().First(f => f.Instance.Label == label).Find("input").Input(value);
        WebTestHost.Settle(layout);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    /// <summary>What the labelled text field currently shows.</summary>
    private static string? FieldValue(IRenderedComponent<ZoatStudio.Web.Components.Layout.MainLayout> layout, string label) =>
        layout.FindComponents<MudTextField<string>>().First(f => f.Instance.Label == label).Find("input").GetAttribute("value");

    /// <summary>The page has three file inputs, in the order schema, source sample, target sample.</summary>
    private static void Upload(IRenderedComponent<ZoatStudio.Web.Components.Layout.MainLayout> layout, int input, InputFileContent file) =>
        layout.FindComponents<Microsoft.AspNetCore.Components.Forms.InputFile>()[input].UploadFiles(file);

    [Test]
    public async Task TestOpen_WhenAPathIsTypedAndOpenClicked_ShowsTheProjectInTheExplorer()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Project folder", host.CopyProject());

        // Act
        layout.Find("button[data-action='open']").Click();

        // Assert
        layout.WaitForState(() => layout.FindAll("[data-path='schemas/customer.xsd']").Count == 1, Wait);
        Assert.That(layout.Find("[data-path='schemas/customer.xsd']"), Is.Not.Null);
        Assert.That(host.State.Project, Is.Not.Null);
        Assert.That(layout.Find("button[data-command='generate']").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task TestOpen_WhenTheFolderHasNoProject_ShowsTheErrorInTheDiagnosticsPanel()
    {
        // Arrange
        await using var host = new WebTestHost();
        Directory.CreateDirectory(host.NewFolder("empty"));
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Project folder", host.NewFolder("empty"));

        // Act
        layout.Find("button[data-action='open']").Click();

        // Assert
        Assert.That(host.State.Project, Is.Null);
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2040"));
    }

    [Test]
    public async Task TestOpen_WhenAFolderWasOpenedBefore_OffersItAsARecentProjectAndReopensIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.CopyProject();
        await host.State.OpenAsync(folder, CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        // Compare the attribute in code: a Windows path has backslashes, which a CSS selector would read as escapes.
        WebTestHost.Settle(layout);
        await layout.InvokeAsync(() => layout.FindAll("[data-recent]").Single(e => e.GetAttribute("data-recent") == Path.GetFullPath(folder)).Click());

        // Assert
        Assert.That(host.State.Project!.Folder, Is.EqualTo(Path.GetFullPath(folder)));
        Assert.That(host.State.Diagnostics, Is.Empty);
    }

    [Test]
    public async Task TestNewProject_WhenFolderAndNameAreGiven_CreatesTheLayoutAndOpensIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Folder", host.NewFolder("fresh"));
        Type(layout, "Name", "Fresh project");

        // Act
        layout.Find("button[data-action='create']").Click();

        // Assert
        layout.WaitForState(() => layout.FindAll("[data-project-name]").Count == 1, Wait);
        Assert.That(layout.Find("[data-project-name]").TextContent, Is.EqualTo("Fresh project"));
        Assert.That(host.State.Project!.Manifest.Name, Is.EqualTo("Fresh project"));
        Assert.That(Directory.Exists(Path.Combine(host.NewFolder("fresh"), "samples", "source")), Is.True);
    }

    [Test]
    public async Task TestNewProject_WhenFolderAlreadyHoldsOne_ShowsZS2046()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Folder", host.CopyProject());
        Type(layout, "Name", "Again");

        // Act
        layout.Find("button[data-action='create']").Click();

        // Assert
        Assert.That(host.State.Project, Is.Null);
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2046"));
    }

    [Test]
    public async Task TestUpload_WhenSchemasAndSamplesAreChosen_AreAddedToTheirFoldersAndListedInTheExplorer()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        Upload(layout, 0, InputFileContent.CreateFromText(Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), "customer.xsd"));
        Upload(layout, 1, InputFileContent.CreateFromText("<Customer/>", "c1.xml"));
        Upload(layout, 2, InputFileContent.CreateFromText("<Person/>", "p1.xml"));

        // Assert
        Assert.That(File.Exists(Path.Combine(host.NewFolder("p"), "schemas", "customer.xsd")), Is.True);
        Assert.That(File.ReadAllText(Path.Combine(host.NewFolder("p"), "samples", "source", "c1.xml")), Is.EqualTo("<Customer/>"));
        Assert.That(File.Exists(Path.Combine(host.NewFolder("p"), "samples", "target", "p1.xml")), Is.True);
        Assert.That(layout.Find("[data-uploaded]").TextContent, Does.Contain("schemas/customer.xsd").And.Contain("samples/source/c1.xml"));
        Assert.That(layout.FindAll("[data-path]").Count, Is.EqualTo(3));
    }

    [Test]
    public async Task TestUpload_WhenTheFileIsNotAcceptable_ShowsZS2048AndWritesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        Upload(layout, 0, InputFileContent.CreateFromText("hello", "notes.txt"));

        // Assert
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2048"));
        Assert.That(Directory.GetFiles(Path.Combine(host.NewFolder("p"), "schemas")), Is.Empty);
    }

    [Test]
    public async Task TestNewMapping_WhenTheFormIsFilledAndSaved_AddsAMappingWithItsRootRule()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(Core.Projects.ProjectFileKind.Schema, "customer.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd"), false, CancellationToken.None);
        await host.State.AddFileAsync(Core.Projects.ProjectFileKind.Schema, "person.xsd", Fixtures.Read("projects", "customer-integration", "schemas", "person.xsd"), false, CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        Type(layout, "Id", "customer-to-person");
        layout.Find("[data-field='source.schema']").Change("schemas/customer.xsd");
        WebTestHost.Settle(layout);
        layout.Find("[data-field='target.schema']").Change("schemas/person.xsd");
        WebTestHost.Settle(layout);
        layout.WaitForState(() => FieldValue(layout, "Source root element") == "Customer" && FieldValue(layout, "Target root element") == "Person", TimeSpan.FromSeconds(10));
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();
        await host.State.SaveAsync(CancellationToken.None);

        // Assert
        var mapping = host.State.Project!.Mappings.Single();
        Assert.That(mapping.Definition.Source.Root, Is.EqualTo("Customer"), "the root is filled in from the schema");
        Assert.That(mapping.Definition.Target.Root, Is.EqualTo("Person"));
        Assert.That(mapping.Definition.Rules.Single().Node, Is.EqualTo(RuleNode.Container));
        Assert.That(File.Exists(Path.Combine(host.NewFolder("p"), "mappings", "customer-to-person.mapping.json")), Is.True);
        Assert.That(layout.Find("[data-path='mappings/customer-to-person.mapping.json']"), Is.Not.Null);
    }

    [Test]
    public async Task TestNewMapping_WhenTheIdIsMissing_ShowsZS2050()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();

        // Assert
        Assert.That(host.State.Project!.Mappings, Is.Empty);
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2050"));
    }

    [Test]
    public async Task TestNewMapping_WhenOnlyASampleIsPickedAndNoXsd_FillsTheRootFromTheSampleAndTheMappingPageLoadsIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(Core.Projects.ProjectFileKind.SourceSample, "c.xml", "<Customer><Name>Ann</Name></Customer>", false, CancellationToken.None);
        await host.State.AddFileAsync(Core.Projects.ProjectFileKind.TargetSample, "p.xml", "<Person><FullName>Ann</FullName></Person>", false, CancellationToken.None);
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Id", "m1");

        // Act
        layout.Find("[data-field='source.sample:samples/source/c.xml']").Change(true);
        WebTestHost.Settle(layout);
        layout.WaitForState(() => FieldValue(layout, "Source root element") == "Customer", TimeSpan.FromSeconds(10));
        layout.Find("[data-field='target.sample:samples/target/p.xml']").Change(true);
        WebTestHost.Settle(layout);
        layout.WaitForState(() => FieldValue(layout, "Target root element") == "Person", TimeSpan.FromSeconds(10));
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();

        // Assert
        var mapping = host.State.CurrentMapping!.Definition;
        Assert.That((mapping.Source.Root, mapping.Target.Root), Is.EqualTo(("Customer", "Person")));
        Assert.That(mapping.Source.SampleRefs, Is.EqualTo(new[] { "samples/source/c.xml" }));
        await host.State.SaveAsync(CancellationToken.None);
        await using var second = new WebTestHost();   // a fresh circuit that opens the saved project, as a reload would
        await second.State.OpenAsync(host.NewFolder("p"), CancellationToken.None);
        var page = second.RenderInLayout<ZoatStudio.Web.Components.Workspaces.MappingWorkspacePage>();
        page.WaitForState(() => page.FindAll("[data-source]").Count > 0, TimeSpan.FromSeconds(10));
        Assert.That(page.FindAll("[data-source]").Select(e => e.GetAttribute("data-source")), Does.Contain("/Customer/Name"));
        Assert.That(page.Find("section.diagnostics").TextContent, Does.Not.Contain("ZS1010"));
    }

    [Test]
    public async Task TestNewMapping_WhenNeitherASchemaNorASampleIsPicked_ShowsZS2059AndAddsNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Id", "m1");
        Type(layout, "Source root element", "A");
        Type(layout, "Target root element", "B");

        // Act
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();

        // Assert
        Assert.That(host.State.Project!.Mappings, Is.Empty);
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2059"));
    }

    [Test]
    public async Task TestNewMapping_WhenTheRootsAreMissing_ShowsZS2058AndAddsNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Id", "m1");

        // Act
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();

        // Assert
        Assert.That(host.State.Project!.Mappings, Is.Empty);
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("ZS2058"));
    }

    [Test]
    public async Task TestSave_WhenAMappingWasAdded_ShowsTheUnsavedMarkUntilSaved()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("p"), "P", CancellationToken.None);
        await host.State.AddFileAsync(Core.Projects.ProjectFileKind.SourceSample, "a.xml", "<A/>", false, CancellationToken.None);
        var layout = host.RenderInLayout<Home>();
        Type(layout, "Id", "m1");
        layout.Find("[data-field='source.sample:samples/source/a.xml']").Change(true);
        WebTestHost.Settle(layout);
        layout.WaitForState(() => FieldValue(layout, "Source root element") == "A", TimeSpan.FromSeconds(10));
        layout.Find("[data-field='target.sample:samples/source/a.xml']").Change(true);
        WebTestHost.Settle(layout);
        layout.WaitForState(() => FieldValue(layout, "Target root element") == "A", TimeSpan.FromSeconds(10));
        WebTestHost.Settle(layout);
        layout.Find("button[data-action='add-mapping']").Click();
        var before = layout.Find("button[data-command='save']").TextContent;

        // Act
        layout.Find("button[data-command='save']").Click();

        // Assert
        Assert.That(before, Does.Contain("*"));
        layout.WaitForState(() => !layout.Find("button[data-command='save']").TextContent.Contains('*'), Wait);
        Assert.That(layout.Find("button[data-command='save']").TextContent, Does.Not.Contain("*"));
        Assert.That(File.Exists(Path.Combine(host.NewFolder("p"), "mappings", "m1.mapping.json")), Is.True);
    }

    [Test]
    public async Task TestGenerateAndRunTests_WhenClicked_WriteXsltAndShowPassingCases()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var layout = host.RenderInLayout<Home>();

        // Act
        layout.Find("button[data-command='generate']").Click();
        layout.WaitForState(() => layout.FindAll("[data-path='generated/customer-to-person.xslt']").Count == 1, Wait);
        Assert.That(layout.Find("[data-path='generated/customer-to-person.xslt']"), Is.Not.Null);
        layout.WaitForState(() => layout.FindAll("[data-test-output]").Any(o => o.TextContent.Contains("wrote generated/")), Wait);
        Assert.That(layout.Find("[data-test-output]").TextContent, Does.Contain("wrote generated/"));
        // The buttons are disabled while an operation runs, and a click on a disabled button does nothing.
        layout.WaitForState(() => !layout.Find("button[data-command='test']").HasAttribute("disabled"), Wait);
        Assert.That(layout.Find("button[data-command='test']").HasAttribute("disabled"), Is.False);
        layout.Find("button[data-command='test']").Click();

        // Assert
        layout.WaitForState(() => layout.Find("[data-test-output]").TextContent.Contains("PASS customer-to-person/") && layout.FindAll("[data-busy]").Count == 0, Wait);
        Assert.That(layout.Find("[data-test-output]").TextContent, Does.Contain("PASS customer-to-person/"));
        Assert.That(layout.FindAll("[data-busy]"), Is.Empty);
    }

    [Test]
    public async Task TestDocumentsUpload_WhenAnXsdAndASampleAreChosen_ShowsTheStructureTree()
    {
        // Arrange
        await using var host = new WebTestHost();
        var panel = host.Context.Render<DocumentPanel>(p => p.Add(d => d.Title, "Source"));
        var xsd = Fixtures.Read("projects", "customer-integration", "schemas", "customer.xsd");

        // Act
        panel.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromText(xsd, "customer.xsd"));

        // Assert
        panel.WaitForState(() => panel.FindAll("ul.tree .node").Count > 1, Wait);
        Assert.That(panel.FindAll("ul.tree .node").Count, Is.GreaterThan(1));
        Assert.That(panel.Find("ul.tree .node").TextContent, Does.Contain("Customer"));
        Assert.That(panel.Markup, Does.Contain("customer.xsd"));
    }

    [Test]
    public async Task TestDocumentsUpload_WhenTheXmlIsBroken_ShowsADiagnosticAndNoTree()
    {
        // Arrange
        await using var host = new WebTestHost();
        var panel = host.Context.Render<DocumentPanel>(p => p.Add(d => d.Title, "Source"));

        // Act
        panel.FindComponent<Microsoft.AspNetCore.Components.Forms.InputFile>().UploadFiles(InputFileContent.CreateFromText("<a><b></a>", "bad.xml"));

        // Assert
        panel.WaitForState(() => panel.FindAll(".diagnostic").Count > 0, Wait);
        Assert.That(panel.FindAll(".diagnostic").Count, Is.GreaterThan(0));
        Assert.That(panel.FindAll("ul.tree"), Is.Empty);
    }
}
