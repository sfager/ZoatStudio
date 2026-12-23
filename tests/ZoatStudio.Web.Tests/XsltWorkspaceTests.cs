using Bunit;
using Microsoft.Extensions.DependencyInjection;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Web.Components.Layout;
using ZoatStudio.Web.Components.Workspaces;
using ZoatStudio.Web.Services;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class XsltWorkspaceTests
{
    private static readonly DateTimeOffset Stamp = new(2026, 12, 23, 10, 0, 0, TimeSpan.Zero);

    /// <summary>The sample project open on the XSLT page. Rules: r-person, r-fullname, r-location (container), r-street, r-city (suggested).</summary>
    private static async Task<IRenderedComponent<MainLayout>> OpenXslt(WebTestHost host)
    {
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        host.Context.Services.GetRequiredService<ZoatStudio.Web.Services.MappingWorkspace>().Clock = () => Stamp;
        var layout = host.RenderInLayout<XsltWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-template]").Count > 0, TimeSpan.FromSeconds(10));
        UntilTrue(() => Xslt(host).CompileRuns >= 1);
        WebTestHost.Settle(layout);
        return layout;
    }

    private static XsltWorkspace Xslt(WebTestHost host) => host.Context.Services.GetRequiredService<XsltWorkspace>();

    private static ZoatStudio.Core.Mapping.MappingDefinition Definition(WebTestHost host) => host.State.CurrentMapping!.Definition;

    private static void Select(IRenderedComponent<MainLayout> layout, string ruleId)
    {
        layout.InvokeAsync(() => layout.Find($"[data-template='{ruleId}'] button").Click()).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    private static void Click(IRenderedComponent<MainLayout> layout, string action)
    {
        layout.InvokeAsync(() => layout.Find($"[data-action='{action}']").Click()).GetAwaiter().GetResult();
        WebTestHost.Settle(layout);
    }

    private static void UntilTrue(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(10);
        while (!condition() && DateTime.UtcNow < deadline) { Thread.Sleep(20); }
        Assert.That(condition(), Is.True, "the condition did not become true within 10 s");
    }

    [Test]
    public async Task TestPage_WhenAMappingIsOpen_ListsTheContainerTemplatesAndGeneratesTheStylesheetInMemory()
    {
        // Arrange
        await using var host = new WebTestHost();

        // Act
        var layout = await OpenXslt(host);

        // Assert
        Assert.That(layout.FindAll("[data-template]").Select(e => e.GetAttribute("data-template")), Is.EqualTo(new[] { "r-person", "r-location" }));
        Assert.That(Xslt(host).Xslt, Does.Contain("mode=\"r-person\"").And.Contain("mode=\"r-location\"").And.Not.Contain("CityName"));
        Assert.That(Xslt(host).Markers, Is.Empty);
        Assert.That(Directory.Exists(Path.Combine(host.State.Project!.Folder, "generated")) && Directory.GetFiles(Path.Combine(host.State.Project.Folder, "generated")).Length > 0, Is.False,
            "viewing the stylesheet writes nothing to disk");
    }

    [Test]
    public async Task TestSelectLine_WhenALineBelongsToARule_SelectsTheSmallestRuleThatContainsItAndRevealsItsLines()
    {
        // Arrange
        await using var host = new WebTestHost();
        await OpenXslt(host);
        var lines = Xslt(host).Generation!.RuleLines;

        // Act
        Xslt(host).SelectLine(lines["r-street"].Start);
        var street = (host.State.SelectedRuleId, Xslt(host).SelectedRange);
        Xslt(host).SelectLine(lines["r-location"].Start);
        var location = host.State.SelectedRuleId;
        Xslt(host).SelectLine(100000);

        // Assert
        Assert.That(street, Is.EqualTo(("r-street", (ZoatStudio.Core.Abstractions.LineRange?)lines["r-street"])));
        Assert.That(location, Is.EqualTo("r-location"));
        Assert.That(host.State.SelectedRuleId, Is.EqualTo("r-location"), "a line outside every rule leaves the selection alone");
    }

    [Test]
    public async Task TestCreateOverride_WhenARuleIsAContainer_CopiesItsGeneratedTemplateAndTheOutputStaysTheSame()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        var before = Xslt(host).Xslt;
        Select(layout, "r-location");

        // Act
        Click(layout, "override-create");

        // Assert
        var item = Definition(host).Overrides.Single();
        Assert.That((item.RuleId, item.UpdatedAt), Is.EqualTo(("r-location", (DateTimeOffset?)Stamp)));
        Assert.That(item.Xslt, Does.StartWith("<xsl:template").And.Contain("mode=\"r-location\"").And.Contain("StreetAddress"));
        Assert.That(Xslt(host).Draft, Is.EqualTo(item.Xslt));
        Assert.That(host.State.IsDirty, Is.True);
        Assert.That(layout.Find("[data-template='r-location']").GetAttribute("data-has-override"), Is.EqualTo("true"));
        Assert.That(layout.FindAll("[data-template='r-person'] [data-override-badge]"), Is.Empty);
        Assert.That(StripComments(Xslt(host).Xslt), Is.EqualTo(StripComments(before)));
    }

    [Test]
    public async Task TestApplyDraft_WhenTheTextIsChangedAndValid_StoresItAndTheStylesheetUsesIt()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        Select(layout, "r-location");
        Click(layout, "override-create");
        var changed = Definition(host).Overrides.Single().Xslt.Replace("<StreetAddress>", "<Street>").Replace("</StreetAddress>", "</Street>");
        Xslt(host).SetDraft(changed);
        WebTestHost.Settle(layout);

        // Act
        var enabledBefore = !layout.Find("[data-action='override-apply']").HasAttribute("disabled");
        Click(layout, "override-apply");

        // Assert
        Assert.That(enabledBefore, Is.True);
        Assert.That(Definition(host).Overrides.Single().Xslt, Is.EqualTo(changed));
        Assert.That(Xslt(host).Xslt, Does.Contain("<Street>").And.Not.Contain("<StreetAddress>"));
        Assert.That(Xslt(host).DraftChanged, Is.False);
        Assert.That(layout.Find("[data-action='override-apply']").HasAttribute("disabled"), Is.True);
    }

    [Test]
    public async Task TestApplyDraft_WhenTheTextIsNotATemplateForTheRule_ShowsWhyAndChangesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        Select(layout, "r-location");
        Click(layout, "override-create");
        var stored = Definition(host).Overrides.Single().Xslt;

        // Act
        Xslt(host).SetDraft(stored.Replace("mode=\"r-location\"", "mode=\"other\""));
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-override-problem]").TextContent, Does.Contain("mode must be \"r-location\""));
        Assert.That(layout.Find("[data-action='override-apply']").HasAttribute("disabled"), Is.True);
        Assert.That(Xslt(host).ApplyDraft(), Is.False);
        Assert.That(Definition(host).Overrides.Single().Xslt, Is.EqualTo(stored));
    }

    [Test]
    public async Task TestOverridePanel_WhenTheStylesheetIsRegeneratedWhileTyping_KeepsTheDraft()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        Select(layout, "r-location");
        Click(layout, "override-create");
        var typing = Definition(host).Overrides.Single().Xslt + "\n<!-- half typed";
        Xslt(host).SetDraft(typing);

        // Act
        Xslt(host).SetIncludeSuggested(true);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(Xslt(host).IncludeSuggested, Is.True);
        Assert.That(Xslt(host).Draft, Is.EqualTo(typing));
    }

    [Test]
    public async Task TestRemoveOverride_WhenTheRuleHasOne_ReturnsToTheGeneratedTemplate()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        var generated = Xslt(host).Xslt;
        Select(layout, "r-location");
        Click(layout, "override-create");
        Xslt(host).SetDraft(Xslt(host).Draft.Replace("<StreetAddress>", "<Street>").Replace("</StreetAddress>", "</Street>"));
        Click(layout, "override-apply");

        // Act
        Click(layout, "override-remove");

        // Assert
        Assert.That(Definition(host).Overrides, Is.Empty);
        Assert.That(Xslt(host).Xslt, Is.EqualTo(generated));
        Assert.That(layout.FindAll("[data-override-badge]"), Is.Empty);
        Assert.That(layout.FindAll("[data-action='override-create']"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TestOverridePanel_WhenTheRuleIsAnElementRule_ExplainsThatItHasNoTemplate()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);

        // Act
        host.State.SelectRule("r-street");
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-hint='not-overridable']").TextContent, Does.Contain("Only container and repeat"));
        Assert.That(layout.FindAll("[data-action='override-create']"), Is.Empty);
    }

    [Test]
    public async Task TestCompile_WhenAnOverrideDoesNotCompile_TheErrorNamesTheRuleAndMarksItsLines()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        Select(layout, "r-location");
        Click(layout, "override-create");
        var runs = Xslt(host).CompileRuns;
        var broken = Definition(host).Overrides.Single().Xslt.Replace("select=\"Street\"", "select=\"Street[\"");
        Assert.That(broken, Is.Not.EqualTo(Definition(host).Overrides.Single().Xslt), "the fixture's street path was not found in the copied template");

        // Act
        Xslt(host).SetDraft(broken);
        Click(layout, "override-apply");
        UntilTrue(() => Xslt(host).CompileRuns > runs && Xslt(host).CompileDiagnostics.Count > 0);
        WebTestHost.Settle(layout);

        // Assert
        var error = Xslt(host).CompileDiagnostics.Single(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error);
        Assert.That(error.Code, Is.EqualTo("ZS4002"));
        Assert.That(error.Location?.RuleId, Is.EqualTo("r-location"));
        var range = Xslt(host).Generation!.RuleLines["r-location"];
        Assert.That(Xslt(host).Markers.Any(m => m.Message.StartsWith("ZS4002") && m.StartLine >= range.Start && m.EndLine <= range.End), Is.True);
        Assert.That(layout.Find("[data-compile-problems] li.error").GetAttribute("data-rule"), Is.EqualTo("r-location"));
    }

    [Test]
    public async Task TestIncludeSuggested_WhenSwitchedOn_GeneratesTheSuggestedRuleWithAWarningMarker()
    {
        // Arrange
        await using var host = new WebTestHost();
        await OpenXslt(host);

        // Act
        Xslt(host).SetIncludeSuggested(true);

        // Assert
        Assert.That(Xslt(host).Xslt, Does.Contain("<CityName>"));
        var warning = Xslt(host).Markers.Single(m => m.Message.StartsWith("ZS3005"));
        Assert.That(warning.Severity, Is.EqualTo(ZoatStudio.Core.Diagnostics.Severity.Warning));
        Assert.That(warning.StartLine, Is.EqualTo(Xslt(host).Generation!.RuleLines["r-city"].Start));
    }

    [Test]
    public async Task TestEject_WhenCancelledAtTheConfirmation_ChangesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);

        // Act
        Click(layout, "eject-start");
        var asked = layout.FindAll("[data-eject-confirm]").Count;
        Click(layout, "eject-cancel");

        // Assert
        Assert.That(asked, Is.EqualTo(1));
        Assert.That(layout.FindAll("[data-eject-confirm]"), Is.Empty);
        Assert.That(Xslt(host).IsEjected, Is.False);
        Assert.That(File.Exists(Path.Combine(host.State.Project!.Folder, "ejected", "customer-to-person.xslt")), Is.False);
    }

    [Test]
    public async Task TestEject_WhenConfirmed_WritesTheFileSavesTheProjectAndShowsTheEjectedView()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        var folder = host.State.Project!.Folder;
        Select(layout, "r-location");
        Click(layout, "override-create");
        Assert.That(host.State.IsDirty, Is.True);

        // Act
        Click(layout, "eject-start");
        Click(layout, "eject-confirm");
        UntilTrue(() => host.State.Busy is null && Xslt(host).IsEjected);
        WebTestHost.Settle(layout);

        // Assert
        var file = Path.Combine(folder, "ejected", "customer-to-person.xslt");
        Assert.That(File.ReadAllText(file), Does.Contain("mode=\"r-location\"").And.Contain("maintained by hand"));
        Assert.That(host.State.IsDirty, Is.False, "ejecting saves the project");
        Assert.That(File.ReadAllText(host.State.Project.ManifestFile), Does.Contain("ejected/customer-to-person.xslt"));
        Assert.That(layout.Find("[data-ejected]").TextContent, Does.Contain("ejected/customer-to-person.xslt").And.Contain("no longer regenerates"));
        Assert.That(layout.FindAll("[data-template]"), Is.Empty);
        Assert.That(layout.FindAll("[data-action='override-create']"), Is.Empty);
        Assert.That(Xslt(host).Xslt, Is.EqualTo(File.ReadAllText(file)));
        Assert.That(layout.Find("[data-group='Ejected XSLT']").TextContent, Does.Contain("(1)"));
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2061"));
    }

    [Test]
    public async Task TestEject_WhenTheEjectedFileHasABrokenTemplate_TheCompileErrorShowsOnTheEjectedView()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenXslt(host);
        Click(layout, "eject-start");
        Click(layout, "eject-confirm");
        UntilTrue(() => host.State.Busy is null && Xslt(host).IsEjected);
        var file = Path.Combine(host.State.Project!.Folder, "ejected", "customer-to-person.xslt");
        File.WriteAllText(file, File.ReadAllText(file).Replace("select=\"FirstName\"", "select=\"FirstName[\"").Replace("concat(FirstName", "concat(FirstName["));

        // Act
        var runs = Xslt(host).CompileRuns;
        Xslt(host).Refresh(force: true);   // what opening the tab does: the file is edited elsewhere
        UntilTrue(() => Xslt(host).CompileRuns > runs);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(Xslt(host).CompileDiagnostics.Any(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error && d.Code == "ZS4002"), Is.True);
        Assert.That(layout.Find("[data-compile-problems] li.error").TextContent, Does.Contain("ZS4002"));
    }

    [Test]
    public async Task TestPage_WhenNoProjectIsOpen_SaysSo()
    {
        // Arrange
        await using var host = new WebTestHost();

        // Act
        var layout = host.RenderInLayout<XsltWorkspacePage>();

        // Assert
        Assert.That(layout.Find("[data-empty='no-project']").TextContent, Does.Contain("Open a project"));
    }

    private static string StripComments(string xslt) =>
        System.Text.RegularExpressions.Regex.Replace(System.Text.RegularExpressions.Regex.Replace(xslt, "<!--.*?-->", "", System.Text.RegularExpressions.RegexOptions.Singleline),
            @"\n[ \t]*(?=\n)", "");
}
