using Bunit;
using Microsoft.AspNetCore.Components;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Web.Components.Pages;
using ZoatStudio.Web.Components.Shell;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class ShellTests
{
    private static RenderFragment Markup(string html) => builder => builder.AddMarkupContent(0, html);

    [Test]
    public async Task TestLayout_WhenRenderedWithMudProviders_ShowsCommandBarExplorerAndDiagnostics()
    {
        // Arrange
        await using var host = new WebTestHost();

        // Act
        var layout = host.Context.Render<ZoatStudio.Web.Components.Layout.MainLayout>(p => p.Add(l => l.Body, Markup("<p id=\"body\">hello</p>")));

        // Assert
        Assert.That(layout.Find("#body").TextContent, Is.EqualTo("hello"));
        Assert.That(layout.FindAll("button[data-command]").Select(b => b.GetAttribute("data-command")),
            Is.EqualTo(new[] { "open", "new", "save", "generate", "test", "analyze" }));
        Assert.That(layout.Markup, Does.Contain("No project is open."));
        Assert.That(layout.Find("section.diagnostics").TextContent, Does.Contain("Diagnostics (0)"));
    }

    [Test]
    public async Task TestCommandBar_WhenNoProjectIsOpen_DisablesSaveGenerateAndTests()
    {
        // Arrange
        await using var host = new WebTestHost();

        // Act
        var bar = host.Context.Render<CommandBar>();

        // Assert
        foreach (var command in new[] { "save", "generate", "test" })
        {
            Assert.That(bar.Find($"button[data-command='{command}']").HasAttribute("disabled"), Is.True, command);
        }
        Assert.That(bar.Find("button[data-command='open']").HasAttribute("disabled"), Is.False);
    }

    [Test]
    public async Task TestExplorer_WhenProjectIsOpened_ListsItsFilesByGroup()
    {
        // Arrange
        await using var host = new WebTestHost();
        var explorer = host.Context.Render<ProjectExplorer>();

        // Act
        await explorer.InvokeAsync(() => host.State.OpenAsync(host.CopyProject(), CancellationToken.None));

        // Assert
        var paths = explorer.FindAll("[data-path]").Select(e => e.GetAttribute("data-path")).ToList();
        Assert.That(paths, Does.Contain("schemas/customer.xsd").And.Contain("schemas/person.xsd").And.Contain("mappings/customer-to-person.mapping.json"));
        Assert.That(paths, Has.Some.StartsWith("samples/source/"));
        Assert.That(paths, Has.Some.StartsWith("tests/customer-to-person/"));
        Assert.That(explorer.Find("[data-group='Generated XSLT']").TextContent, Does.Contain("(0)"));
        Assert.That(explorer.Find("[data-project-name]").TextContent, Is.Not.Empty);
    }

    [Test]
    public async Task TestExplorer_WhenXsltIsGenerated_ListsItUnderGeneratedXslt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var explorer = host.Context.Render<ProjectExplorer>();
        await explorer.InvokeAsync(() => host.State.OpenAsync(host.CopyProject(), CancellationToken.None));

        // Act
        await explorer.InvokeAsync(() => host.State.GenerateAsync(CancellationToken.None));

        // Assert
        Assert.That(explorer.Find("[data-path='generated/customer-to-person.xslt']").TextContent.Trim(), Is.EqualTo("customer-to-person.xslt"));
        Assert.That(explorer.Find("[data-group='Generated XSLT']").TextContent, Does.Contain("(1)"));
    }

    [Test]
    public async Task TestExplorer_WhenAFileIsClicked_SelectsIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var explorer = host.Context.Render<ProjectExplorer>();
        await explorer.InvokeAsync(() => host.State.OpenAsync(host.CopyProject(), CancellationToken.None));

        // Act
        explorer.Find("[data-path='schemas/person.xsd']").Click();

        // Assert
        Assert.That(host.State.SelectedFile, Is.EqualTo("schemas/person.xsd"));
    }

    [Test]
    public async Task TestDiagnosticsPanel_WhenDiagnosticsAreMixed_SortsBySeverityAndToggles()
    {
        // Arrange
        await using var host = new WebTestHost();
        var panel = host.Context.Render<DiagnosticsPanel>();
        await host.SetDiagnosticsAsync(panel,
            new Diagnostic(Severity.Info, "ZS0003", "info"),
            new Diagnostic(Severity.Error, "ZS0001", "error"),
            new Diagnostic(Severity.Warning, "ZS0002", "warning"));

        // Act
        var bySeverity = panel.FindAll("tr.diagnostic-row").Select(r => r.QuerySelectorAll("td")[1].TextContent).ToList();
        panel.Find("[data-sort]").Click();
        var asFound = panel.FindAll("tr.diagnostic-row").Select(r => r.QuerySelectorAll("td")[1].TextContent).ToList();

        // Assert
        Assert.That(bySeverity, Is.EqualTo(new[] { "ZS0001", "ZS0002", "ZS0003" }));
        Assert.That(asFound, Is.EqualTo(new[] { "ZS0003", "ZS0001", "ZS0002" }));
        Assert.That(panel.Find("section.diagnostics").TextContent, Does.Contain("Diagnostics (3)"));
    }

    [Test]
    public async Task TestDiagnosticsPanel_WhenARuleDiagnosticIsClicked_SelectsThatRule()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var panel = host.Context.Render<DiagnosticsPanel>();
        await host.SetDiagnosticsAsync(panel,
            new Diagnostic(Severity.Error, "ZS2016", "needs a root", new DiagnosticLocation(File: "mappings/customer-to-person.mapping.json", RuleId: "r-person")));

        // Act
        panel.Find("tr.diagnostic-row").Click();

        // Assert
        Assert.That((host.State.SelectedMappingId, host.State.SelectedRuleId), Is.EqualTo(("customer-to-person", "r-person")));
        Assert.That(panel.Find("tr.diagnostic-row").TextContent, Does.Contain("rule r-person"));
    }

    [Test]
    public async Task TestDiagnosticsPanel_WhenTestsHaveRun_ShowsPassAndFailLines()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var panel = host.Context.Render<DiagnosticsPanel>();

        // Act
        await panel.InvokeAsync(() => host.State.RunTestsAsync(CancellationToken.None));

        // Assert
        Assert.That(panel.Find("[data-test-output]").TextContent, Does.Contain("PASS customer-to-person/"));
    }
}
