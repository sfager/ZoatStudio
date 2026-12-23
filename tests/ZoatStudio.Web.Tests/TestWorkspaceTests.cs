using Bunit;
using Microsoft.Extensions.DependencyInjection;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Engines;
using ZoatStudio.Web.Components.Layout;
using ZoatStudio.Web.Components.Workspaces;
using ZoatStudio.Web.Services;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class TestWorkspaceTests
{
    private static TestWorkspace Tests(WebTestHost host) => host.Context.Services.GetRequiredService<TestWorkspace>();

    private static async Task<IRenderedComponent<MainLayout>> OpenTests(WebTestHost host, Action<string>? prepare = null)
    {
        var folder = host.CopyProject();
        prepare?.Invoke(folder);
        await host.State.OpenAsync(folder, CancellationToken.None);
        var layout = host.RenderInLayout<TestWorkspacePage>();
        layout.WaitForState(() => layout.FindAll("[data-case]").Count > 0, TimeSpan.FromSeconds(10));
        WebTestHost.Settle(layout);
        return layout;
    }

    private static void Click(IRenderedComponent<MainLayout> layout, string selector)
    {
        layout.InvokeAsync(() => layout.Find(selector).Click()).GetAwaiter().GetResult();
        UntilTrue(() => layout.Instance is not null);
        WebTestHost.Settle(layout);
    }

    private static void UntilTrue(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow + TimeSpan.FromSeconds(15);
        while (!condition() && DateTime.UtcNow < deadline) { Thread.Sleep(20); }
        Assert.That(condition(), Is.True, "the condition did not become true within 15 s");
    }

    private static void WaitIdle(WebTestHost host) => UntilTrue(() => host.State.Busy is null);

    /// <summary>A second case beside case-01: the same input, with an expected file chosen by the test.</summary>
    private static void AddSecondCase(string folder, string? expected)
    {
        var cases = Path.Combine(folder, "tests", "customer-to-person");
        File.Copy(Path.Combine(cases, "case-01.input.xml"), Path.Combine(cases, "case-02.input.xml"));
        if (expected is not null)
        {
            File.WriteAllText(Path.Combine(cases, "case-02.expected.xml"), expected);
        }
    }

    [Test]
    public async Task TestPage_WhenNoProjectIsOpen_SaysSo()
    {
        // Arrange
        await using var host = new WebTestHost();

        // Act
        var layout = host.RenderInLayout<TestWorkspacePage>();

        // Assert
        Assert.That(layout.Find("[data-empty='no-project']").TextContent, Does.Contain("Open a project"));
    }

    [Test]
    public async Task TestRunAll_WhenTheCaseMatches_ShowsPassAndKeepsThePanelLines()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host);

        // Act
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-case='case-01']").GetAttribute("data-status"), Is.EqualTo("pass"));
        Assert.That(layout.Find("[data-detail-status]").GetAttribute("data-detail-status"), Is.EqualTo("pass"));
        Assert.That(host.State.TestOutput, Does.Contain("PASS customer-to-person/case-01"));
        Assert.That(layout.FindAll("[data-diff-editor]"), Has.Count.EqualTo(1));
        Assert.That(layout.Find("[data-code-editor='output']").Attributes["data-readonly"]!.Value, Is.EqualTo("true"));
    }

    [Test]
    public async Task TestRunAll_WhenTheOutputDiffersFromExpected_ShowsFailAndTheDifference()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host, folder =>
        {
            var expected = Path.Combine(folder, "tests", "customer-to-person", "case-01.expected.xml");
            File.WriteAllText(expected, File.ReadAllText(expected).Replace("John Smith", "Eve Jones"));
        });

        // Act
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-case='case-01']").GetAttribute("data-status"), Is.EqualTo("fail"));
        Assert.That(layout.Find("[data-case-diagnostics]").TextContent, Does.Contain("ZS4006"));
        Assert.That(host.State.TestOutput, Does.Contain("FAIL customer-to-person/case-01"));
    }

    [Test]
    public async Task TestRunCase_WhenOneOfTwoCasesRuns_ReplacesOnlyThatResult()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host, folder => AddSecondCase(folder, "<Person/>"));
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        var secondBefore = host.State.Tests.Get("customer-to-person", "case-02");
        var firstBefore = host.State.Tests.Get("customer-to-person", "case-01");

        // Act
        layout.InvokeAsync(() => layout.Find("[data-case='case-01'] [data-action='run-case']").Click()).GetAwaiter().GetResult();
        UntilTrue(() => !ReferenceEquals(host.State.Tests.Get("customer-to-person", "case-01"), firstBefore));
        WaitIdle(host);

        // Assert
        Assert.That(secondBefore, Is.Not.Null);
        Assert.That(host.State.Tests.Get("customer-to-person", "case-02"), Is.SameAs(secondBefore), "run one must not wipe the other results");
        Assert.That(secondBefore!.Result.Passed, Is.False);
        Assert.That(host.State.Tests.Get("customer-to-person", "case-01")!.Result.Passed, Is.True);
    }

    [Test]
    public async Task TestRunAll_WhenACaseHasNoExpectedFile_ShowsOnlyTheOutput()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host, folder => AddSecondCase(folder, null));

        // Act
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        Click(layout, "[data-case='case-02']");
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.FindAll("[data-diff-editor]"), Is.Empty);
        Assert.That(layout.Find("[data-hint='no-expected']").TextContent, Does.Contain("no expected file"));
        Assert.That(layout.FindAll("[data-code-editor='output']"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TestRunAll_WhenSuggestedRulesAreIncluded_LabelsTheResultAsPreview()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host);

        // Act
        layout.InvokeAsync(() => layout.Find("[data-field='include-suggested']").Change(true)).GetAwaiter().GetResult();
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-case='case-01'] [data-badge]").TextContent, Does.Contain("preview"));
        Assert.That(layout.FindAll("[data-preview-result]"), Has.Count.EqualTo(1));
        Assert.That(host.State.TestOutput.Single(), Does.Contain("preview"));
    }

    [Test]
    public async Task TestRunAll_WhenTheMappingChangesAfterwards_MarksTheResultStale()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host);
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        var definition = host.State.CurrentMapping!.Definition;

        // Act
        host.State.ReplaceDefinition(definition.Id, definition with { Name = definition.Name + " (edited)" });
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-case='case-01'] [data-badge]").TextContent, Does.Contain("stale"));
        Assert.That(layout.FindAll("[data-stale]"), Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TestRunAll_WhenTheMappingIsEjected_RunsTheFileAndSaysSuggestedRulesDoNotApply()
    {
        // Arrange
        await using var host = new WebTestHost();
        var layout = await OpenTests(host);
        await host.State.EjectAsync(CancellationToken.None);
        WebTestHost.Settle(layout);

        // Act
        Click(layout, "[data-action='run-all']");
        WaitIdle(host);
        WebTestHost.Settle(layout);

        // Assert
        Assert.That(layout.Find("[data-ejected]").TextContent, Does.Contain("hand-maintained"));
        Assert.That(layout.FindAll("[data-field='include-suggested']"), Is.Empty);
        Assert.That(layout.Find("[data-case='case-01']").GetAttribute("data-status"), Is.EqualTo("pass"));
    }

    [Test]
    public async Task TestRunAll_WhenTheProjectHasNoTestCases_SaysHowToAddOne()
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.CopyProject();
        Directory.Delete(Path.Combine(folder, "tests"), true);
        await host.State.OpenAsync(folder, CancellationToken.None);

        // Act
        var layout = host.RenderInLayout<TestWorkspacePage>();
        UntilTrue(() => layout.FindAll("[data-empty='no-cases']").Count == 1);

        // Assert
        Assert.That(layout.Find("[data-empty='no-cases']").TextContent, Does.Contain("name.input.xml"));
    }

    [Test]
    public void TestDiffTexts_WhenOnlyLayoutDiffers_GivesTheSameText()
    {
        // Arrange
        var expected = "<?xml version=\"1.0\"?>\n<a>\n    <b x=\"1\" y=\"2\">t</b>\n    <c/>\n</a>";
        var actual = "<a><b x=\"1\" y=\"2\">t</b><c /></a>";

        // Act
        var (left, right) = TestWorkspace.DiffTexts(expected, actual);

        // Assert
        Assert.That(left, Is.EqualTo(right));
    }

    [Test]
    public void TestDiffTexts_WhenASideIsNotXml_ShowsItAsItIs()
    {
        // Arrange / Act
        var (left, right) = TestWorkspace.DiffTexts("<a><b></a>", "<a/>");

        // Assert
        Assert.That(left, Is.EqualTo("<a><b></a>"));
        Assert.That(right, Is.EqualTo("<a />"));
    }

    [Test]
    public void TestOutputMarkers_WhenDiagnosticsHaveLines_OnlySchemaViolationsMarkTheOutput()
    {
        // Arrange
        var result = new XsltTestCaseResult("c", false, "<a/>", [],
        [
            new Diagnostic(Severity.Error, EngineDiagnosticCodes.OutputSchemaViolation, "bad element", new DiagnosticLocation(Line: 3)),
            new Diagnostic(Severity.Error, EngineDiagnosticCodes.RuntimeError, "stylesheet line", new DiagnosticLocation(Line: 40)),
            new Diagnostic(Severity.Error, EngineDiagnosticCodes.InputNotReadable, "input line", new DiagnosticLocation(Line: 7)),
        ], TimeSpan.Zero);
        var run = new CaseRun("m", "c", result, null, false, false, null!);

        // Act
        var markers = TestWorkspace.OutputMarkers(run);

        // Assert
        Assert.That(markers.Select(m => (m.StartLine, m.Message)), Is.EqualTo(new[] { (3, "bad element") }));
    }

    [Test]
    public async Task TestCaseDetail_WhenTheTransformationMessagedAndFailed_ShowsTheMessagesAndNoOutput()
    {
        // Arrange
        await using var host = new WebTestHost();
        var result = new XsltTestCaseResult("c", false, null, ["stopped: unknown country code"],
            [new Diagnostic(Severity.Error, EngineDiagnosticCodes.RuntimeError, "terminated", new DiagnosticLocation(RuleId: "r-person"))], TimeSpan.FromMilliseconds(5));
        var run = new CaseRun("m", "c", result, null, false, false, null!);

        // Act
        var cut = host.Context.Render<CaseDetail>(p => p.Add(c => c.Run, run).Add(c => c.Stale, false));

        // Assert
        Assert.That(cut.Find("[data-messages]").TextContent, Does.Contain("unknown country code"));
        Assert.That(cut.Find("[data-case-diagnostics] li").GetAttribute("data-rule"), Is.EqualTo("r-person"));
        Assert.That(cut.FindAll("[data-hint='no-output']"), Has.Count.EqualTo(1));
    }

    public static IEnumerable<string> ScenarioNames() =>
        Directory.GetDirectories(Fixtures.Path("scenarios")).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal);

    /// <summary>
    /// The done-when item "all fixture test cases can run from the UI". Every scenario folder is made into a project (the folder is the
    /// project, source.xml and expected-output.xml become its one test case) and run through the call the Run all button makes.
    /// </summary>
    [TestCaseSource(nameof(ScenarioNames))]
    public async Task TestRunTestCases_WhenAFixtureScenarioIsOpenedAsAProject_ItsCaseRunsAndPasses(string scenario)
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.NewFolder("scenario-" + scenario);
        CopyFolder(Fixtures.Path("scenarios", scenario), folder);
        File.WriteAllText(Path.Combine(folder, "Scenario.zoatstudio.json"),
            "{ \"formatVersion\": \"1.0\", \"name\": \"" + scenario + "\", \"mappings\": [\"mapping.json\"], \"engines\": { \"1.0\": \"xslcompiledtransform\", \"2.0\": \"xmlzoat\" } }");
        Assert.That(await host.State.OpenAsync(folder, CancellationToken.None), Is.True, string.Join("; ", host.State.Diagnostics.Select(d => d.Code + " " + d.Message)));
        var id = host.State.Project!.Mappings.Single().Definition.Id;
        var cases = Path.Combine(folder, "tests", id);
        Directory.CreateDirectory(cases);
        File.Copy(Path.Combine(folder, "source.xml"), Path.Combine(cases, "case-01.input.xml"));
        File.Copy(Path.Combine(folder, "expected-output.xml"), Path.Combine(cases, "case-01.expected.xml"));
        if (File.Exists(Path.Combine(folder, "parameters.json")))
        {
            File.Copy(Path.Combine(folder, "parameters.json"), Path.Combine(cases, "case-01.parameters.json"));
        }

        // Act
        await host.State.RunTestCasesAsync(id, null, false, CancellationToken.None);

        // Assert
        var run = host.State.Tests.Get(id, "case-01");
        Assert.That(run, Is.Not.Null, "the case did not run: " + string.Join("; ", host.State.Diagnostics.Select(d => d.Code + " " + d.Message)));
        Assert.That(run!.Result.Passed, Is.True, string.Join("; ", run.Result.Diagnostics.Select(d => d.Code + " " + d.Message)));
        Assert.That(host.State.TestOutput, Does.Contain($"PASS {id}/case-01"));
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (var directory in Directory.GetDirectories(from))
        {
            CopyFolder(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }
}
