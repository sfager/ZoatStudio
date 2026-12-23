using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;
using ZoatStudio.Core.Projects;
using ZoatStudio.Web.Services;

namespace ZoatStudio.Web.Tests;

[TestFixture]
public class WorkspaceStateTests
{
    [Test]
    public async Task TestOpenAsync_WhenFolderIsAProject_HoldsItCleanAndRemembersTheFolder()
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.CopyProject();
        var raised = 0;
        host.State.Changed += () => raised++;

        // Act
        var opened = await host.State.OpenAsync(folder, CancellationToken.None);

        // Assert
        Assert.That(opened, Is.True);
        Assert.That(host.State.Project!.Manifest.Name, Is.Not.Empty);
        Assert.That(host.State.IsDirty, Is.False);
        Assert.That(host.State.RecentFolders, Is.EqualTo(new[] { Path.GetFullPath(folder) }));
        Assert.That(raised, Is.GreaterThan(0));
    }

    [TestCase("")]
    [TestCase("   ")]
    public async Task TestOpenAsync_WhenPathIsBlank_ReportsADiagnosticAndKeepsTheOldProject(string path)
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var before = host.State.Project;

        // Act
        var opened = await host.State.OpenAsync(path, CancellationToken.None);

        // Assert
        Assert.That(opened, Is.False);
        Assert.That(host.State.Project, Is.SameAs(before));
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2040"));
    }

    [Test]
    public async Task TestOpenAsync_WhenFolderHasNoProject_ReportsZS2040()
    {
        // Arrange
        await using var host = new WebTestHost();
        Directory.CreateDirectory(host.NewFolder("empty"));

        // Act
        var opened = await host.State.OpenAsync(host.NewFolder("empty"), CancellationToken.None);

        // Assert
        Assert.That(opened, Is.False);
        Assert.That(host.State.Project, Is.Null);
        Assert.That(host.State.Diagnostics.Select(d => d.Code), Does.Contain("ZS2040"));
    }

    [Test]
    public async Task TestSaveAsync_WhenProjectIsOpenedAndSaved_LeavesEveryFileByteIdentical()
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.CopyProject();
        await host.State.OpenAsync(folder, CancellationToken.None);
        var files = Directory.GetFiles(folder, "*.json", SearchOption.AllDirectories);
        var before = files.ToDictionary(f => f, File.ReadAllBytes);

        // Act
        await host.State.SaveAsync(CancellationToken.None);

        // Assert
        Assert.That(files, Is.Not.Empty);
        foreach (var file in files)
        {
            Assert.That(File.ReadAllBytes(file), Is.EqualTo(before[file]), file);
        }
        Assert.That(host.State.IsDirty, Is.False);
    }

    [Test]
    public async Task TestAddMapping_WhenAdded_IsDirtyUntilSavedAndThenSurvivesReopening()
    {
        // Arrange
        await using var host = new WebTestHost();
        var created = await host.State.CreateAsync(host.NewFolder("new"), "Demo", CancellationToken.None);
        var source = new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);
        var target = new DocumentSpec("B", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);

        // Act
        var added = host.State.AddMapping("a-to-b", "A to B", source, target);
        var dirtyBeforeSave = host.State.IsDirty;
        await host.State.SaveAsync(CancellationToken.None);
        await host.State.OpenAsync(host.NewFolder("new"), CancellationToken.None);

        // Assert
        Assert.That(created && added, Is.True);
        Assert.That(dirtyBeforeSave, Is.True);
        Assert.That(host.State.IsDirty, Is.False);
        Assert.That(host.State.Project!.Mappings.Single().Definition.Id, Is.EqualTo("a-to-b"));
    }

    [Test]
    public async Task TestAddMapping_WhenIdIsInvalid_ReportsZS2050AndStaysClean()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.CreateAsync(host.NewFolder("new"), "Demo", CancellationToken.None);
        var spec = new DocumentSpec("A", new Dictionary<string, string>(), null, ["samples/source/x.xml"]);

        // Act
        var added = host.State.AddMapping("not valid", "x", spec, spec);

        // Assert
        Assert.That(added, Is.False);
        Assert.That(host.State.IsDirty, Is.False);
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2050"));
    }

    [Test]
    public async Task TestGenerateAsync_WhenProjectIsValid_WritesXsltAndReportsNoErrors()
    {
        // Arrange
        await using var host = new WebTestHost();
        var folder = host.CopyProject();
        await host.State.OpenAsync(folder, CancellationToken.None);

        // Act
        await host.State.GenerateAsync(CancellationToken.None);

        // Assert
        Assert.That(File.Exists(Path.Combine(folder, "generated", "customer-to-person.xslt")), Is.True);
        Assert.That(host.State.Diagnostics.Where(d => d.Severity == Severity.Error), Is.Empty);
        Assert.That(host.State.TestOutput.Single(), Does.StartWith("customer-to-person: wrote generated/"));
        Assert.That(host.State.Busy, Is.Null);
    }

    [Test]
    public async Task TestRunTestsAsync_WhenCasesExist_ListsPassOrFailPerCase()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);

        // Act
        await host.State.RunTestsAsync(CancellationToken.None);

        // Assert
        Assert.That(host.State.TestOutput, Is.Not.Empty);
        Assert.That(host.State.TestOutput.All(l => l.StartsWith("PASS customer-to-person/")), Is.True, string.Join("\n", host.State.TestOutput));
    }

    [Test]
    public async Task TestRunTestsAsync_WhenCancelledBeforeItStarts_ReportsZS2051AndClearsBusy()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        // Act
        await host.State.RunTestsAsync(cancelled.Token);

        // Assert
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2051"));
        Assert.That(host.State.Busy, Is.Null);
    }

    [Test]
    public async Task TestUpdateBusy_WhenAnOperationRuns_ChangesTheLabelAndWhenIdleDoesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var labels = new List<string?>();
        host.State.Changed += () => labels.Add(host.State.Busy);

        // Act
        host.State.UpdateBusy("ignored while idle");
        await host.State.RunOperationAsync("Analyzing with AI", _ =>
        {
            host.State.UpdateBusy("Analyzing with AI (part 2 of 3)");
            host.State.UpdateBusy("Analyzing with AI (part 2 of 3)");
            return Task.FromResult(new List<Diagnostic>());
        }, CancellationToken.None);

        // Assert
        Assert.That(labels, Is.EqualTo(new string?[] { "Analyzing with AI", "Analyzing with AI (part 2 of 3)", null }));
        Assert.That(host.State.Busy, Is.Null);
    }

    [Test]
    public async Task TestCancel_WhenAnOperationIsRunning_StopsItAndWhenIdleDoesNothing()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var cancelledWhileBusy = false;
        host.State.Changed += () =>
        {
            if (host.State.Busy is not null && !cancelledWhileBusy)
            {
                cancelledWhileBusy = true;
                host.State.Cancel();
            }
        };

        // Act
        host.State.Cancel();
        await host.State.RunTestsAsync(CancellationToken.None);

        // Assert
        Assert.That(cancelledWhileBusy, Is.True);
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2051"));
        Assert.That(host.State.Busy, Is.Null);
    }

    [Test]
    public async Task TestSelect_WhenDiagnosticNamesARule_SelectsItsMappingAndRule()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        var mapping = host.State.Project!.Mappings.Single();
        var diagnostic = new Diagnostic(Severity.Error, "ZS2016", "x", new DiagnosticLocation(File: mapping.RelativePath, RuleId: "r-root"));

        // Act
        host.State.Select(diagnostic);

        // Assert
        Assert.That((host.State.SelectedMappingId, host.State.SelectedRuleId, host.State.SelectedFile),
            Is.EqualTo(("customer-to-person", "r-root", mapping.RelativePath)));
    }

    [Test]
    public async Task TestSelect_WhenDiagnosticHasOnlyAFile_SelectsTheFileAndNoRule()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);
        host.State.SelectFile("mappings/customer-to-person.mapping.json");

        // Act
        host.State.Select(new Diagnostic(Severity.Error, "ZS1001", "x", new DiagnosticLocation(File: "schemas/customer.xsd")));

        // Assert
        Assert.That((host.State.SelectedRuleId, host.State.SelectedFile), Is.EqualTo(((string?)null, "schemas/customer.xsd")));
    }

    [Test]
    public async Task TestAddFileAsync_WhenNameIsRefused_ReportsTheDiagnosticAndReturnsNull()
    {
        // Arrange
        await using var host = new WebTestHost();
        await host.State.OpenAsync(host.CopyProject(), CancellationToken.None);

        // Act
        var relative = await host.State.AddFileAsync(ProjectFileKind.Schema, "notes.txt", "x", false, CancellationToken.None);

        // Assert
        Assert.That(relative, Is.Null);
        Assert.That(host.State.Diagnostics.Single().Code, Is.EqualTo("ZS2048"));
    }

    [Test]
    public async Task TestSetValidation_WhenTheResultIsTheSame_DoesNotNotifyAndKeepsActionDiagnosticsApart()
    {
        // Arrange
        await using var host = new WebTestHost();
        var action = new ZoatStudio.Core.Diagnostics.Diagnostic(ZoatStudio.Core.Diagnostics.Severity.Error, "ZS9001", "action");
        var found = new ZoatStudio.Core.Diagnostics.Diagnostic(ZoatStudio.Core.Diagnostics.Severity.Warning, "ZS9002", "found", new ZoatStudio.Core.Diagnostics.DiagnosticLocation(RuleId: "r"));
        var notifications = 0;
        host.State.Report([action]);
        host.State.Changed += () => notifications++;

        // Act
        host.State.SetValidation([found]);
        host.State.SetValidation([found]);
        host.State.Report([action]);

        // Assert
        Assert.That(notifications, Is.EqualTo(2), "one for the new result, one for the Report; the repeat was ignored");
        Assert.That(host.State.Diagnostics.Select(d => d.Code), Is.EqualTo(new[] { "ZS9001", "ZS9002" }));
    }
}
