using Microsoft.Extensions.AI;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.AI.Tests;

[TestFixture]
public class MappingAnalyzerTests
{
    private readonly AnalyzerHarness _h = new();

    private static string Code(Diagnostic d) => d.Code;

    [Test]
    public async Task TestAnalyzeAsync_WhenReplyIsValid_ReturnsSuggestedAiRulesThatPassValidation()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Diagnostics, Is.Empty, string.Join("; ", analysis.Diagnostics.Select(d => d.Message)));
        var definition = analysis.Definition!;
        var rules = AnalyzerHarness.All(definition.Rules).ToList();
        Assert.That(rules.Select(r => r.Id), Is.EqualTo(new[] { "ai-person", "ai-person-fullname", "ai-person-location", "ai-person-location-streetaddress", "ai-person-location-cityname" }));
        Assert.That(rules.All(r => r.Status == RuleStatus.Suggested && r.Origin == RuleOrigin.Ai), Is.True);
        Assert.That(AnalyzerHarness.Find(definition, "CityName").Confidence, Is.EqualTo(0.6));
        Assert.That(analysis.Questions, Is.EqualTo(new[] { "Is Address always present?" }));
        Assert.That(definition.Unmapped.Source, Is.EqualTo(new[] { "/Customer/@id", "/Customer/Orders" }));
        Assert.That(analysis.PromptVersion, Is.EqualTo("mapping-analysis.v1"));
        Assert.That(client.Requests, Has.Count.EqualTo(1));
        Assert.That(_h.Validator.Validate(definition, _h.Source, _h.Target).Where(d => d.Severity == Severity.Error), Is.Empty);
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenProfileOptsIntoSchemaMode_SendsTheProposalSchema()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        var analyzer = new MappingAnalyzer(client, new ZoatStudio.Mapping.HandWrittenJsonSchemaValidator(), _h.Validator, null, useResponseSchema: true);

        // Act
        await analyzer.AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        var format = (ChatResponseFormatJson)client.Options.Single()!.ResponseFormat!;
        Assert.That(format.Schema, Is.Not.Null);
        Assert.That(format.Schema!.Value.GetRawText(), Does.Contain("unmappedSource"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenCalled_AsksForJsonAtZeroTemperatureAndSendsTheOutlines()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(null, true, "Names are never empty"), CancellationToken.None);

        // Assert
        var request = client.Requests.Single();
        var user = request.Single(m => m.Role == ChatRole.User).Text;
        Assert.That(request[0].Role, Is.EqualTo(ChatRole.System));
        Assert.That(request[0].Text, Does.Contain("formatDate(date, pattern)").And.Contain("You never write XSLT"));
        Assert.That(user, Does.Contain("/Customer").And.Contain("FirstName").And.Contain("/Person").And.Contain("CityName"));
        Assert.That(user, Does.Contain("- Names are never empty"));
        Assert.That(user, Does.Not.Contain("{{"));
        Assert.That(client.Options.Single()!.ResponseFormat, Is.InstanceOf<ChatResponseFormatJson>());
        Assert.That(((ChatResponseFormatJson)client.Options.Single()!.ResponseFormat!).Schema, Is.Null);
        Assert.That(client.Options.Single()!.Temperature, Is.EqualTo(0));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenSharingSampleValues_SendsThemAndWhenNotSharingSendsNone()
    {
        // Arrange
        var shared = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        var withheld = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await _h.Analyzer(shared).AnalyzeAsync(_h.Source, _h.Target, _h.Options(shareSamples: true), CancellationToken.None);
        await _h.Analyzer(withheld).AnalyzeAsync(_h.Source, _h.Target, _h.Options(shareSamples: false), CancellationToken.None);

        // Assert
        var sampleValue = _h.Source.Root.Children.First(c => c.Name == "FirstName").SampleValues[0];
        Assert.That(sampleValue, Is.Not.Empty);
        Assert.That(string.Join("\n", shared.Requests[0].Select(m => m.Text)), Does.Contain(sampleValue));
        Assert.That(string.Join("\n", withheld.Requests[0].Select(m => m.Text)), Does.Not.Contain(sampleValue));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenFirstReplyIsNotJson_SendsOneRepairRequestThatQuotesTheError()
    {
        // Arrange
        var client = new FakeChatClient("I could not produce a mapping, sorry.", Fixtures.Read("ai", "customer-to-person.valid.json"));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Not.Null);
        Assert.That(client.Requests, Has.Count.EqualTo(2));
        var repair = client.Requests[1];
        Assert.That(repair[^2].Role, Is.EqualTo(ChatRole.Assistant));
        Assert.That(repair[^2].Text, Is.EqualTo("I could not produce a mapping, sorry."));
        Assert.That(repair[^1].Role, Is.EqualTo(ChatRole.User));
        Assert.That(repair[^1].Text, Does.Contain("The reply contains no JSON object."));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenFirstReplyBreaksTheContract_RepairQuotesThePointer()
    {
        // Arrange
        var broken = """{ "rules": [ { "target": "Person", "node": "blob" } ] }""";
        var client = new FakeChatClient(broken, Fixtures.Read("ai", "customer-to-person.valid.json"));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Not.Null);
        Assert.That(client.Requests[1][^1].Text, Does.Contain("/rules/0/node"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenModelSendsAFlatListOfRules_RepairsItWithAMessageAboutNesting()
    {
        // Arrange: the first reply is a real one recorded from a live 4B model: right content, no nesting.
        var client = FakeChatClient.FromFixtures("customer-to-person.flat-live.json", "customer-to-person.valid.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Not.Null, string.Join("; ", analysis.Diagnostics.Select(d => d.Message)));
        Assert.That(client.Requests, Has.Count.EqualTo(2));
        Assert.That(client.Requests[1][^1].Text, Does.Contain("exactly one rule").And.Contain("\"children\"").And.Contain("5 top-level rules").And.Contain("'Person'"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTheRootRuleIsWrong_RepairNamesTheTargetRoot()
    {
        // Arrange
        var wrongRoot = """{ "rules": [ { "target": "Human", "node": "container", "context": "/Customer", "confidence": 0.9, "rationale": "x" } ] }""";
        var client = new FakeChatClient(wrongRoot, Fixtures.Read("ai", "customer-to-person.valid.json"));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Not.Null);
        Assert.That(client.Requests[1][^1].Text, Does.Contain("'Human'").And.Contain("'Person'"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenPromptIsBuilt_ExplainsNestingAndAsksForTheCompleteMapping()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        var system = client.Requests[0][0].Text;
        Assert.That(system, Does.Contain("Never return a flat list").And.Contain("complete mapping for the whole target document"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenRepairAlsoFails_ReturnsZS5001AndStopsAfterOneRepair()
    {
        // Arrange
        var client = new FakeChatClient("nope", "{ still not json", Fixtures.Read("ai", "customer-to-person.valid.json"));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Null);
        Assert.That(analysis.Diagnostics.Select(Code), Is.EqualTo(new[] { "ZS5001" }));
        Assert.That(analysis.Diagnostics[0].Severity, Is.EqualTo(Severity.Error));
        Assert.That(client.Requests, Has.Count.EqualTo(2));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenReplyHasHallucinatedPaths_DropsThoseRulesWithZS5010AndKeepsTheRest()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.hallucinated.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        var definition = analysis.Definition!;
        var targets = AnalyzerHarness.All(definition.Rules).Select(r => r.Target).ToList();
        Assert.That(targets, Is.EqualTo(new[] { "Person", "Location", "StreetAddress" }));
        var dropped = analysis.Diagnostics.Where(d => d.Code == "ZS5010").ToList();
        Assert.That(dropped.Select(d => d.Location?.Path), Is.EquivalentTo(new[] { "/Person/FullName", "/Person/Nickname", "/Customer/Phone" }));
        Assert.That(dropped.Single(d => d.Location?.Path == "/Person/FullName").Message, Does.Contain("Surname"));
        Assert.That(analysis.Diagnostics.All(d => d.Severity == Severity.Warning), Is.True);
        Assert.That(definition.Unmapped.Source, Does.Not.Contain("/Customer/Phone"));
        Assert.That(_h.Validator.Validate(definition, _h.Source, _h.Target).Where(d => d.Severity == Severity.Error), Is.Empty);
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenReplyUsesAnUnknownFunction_DropsThatRuleWithZS5011()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.unknown-function.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Diagnostics.Single().Code, Is.EqualTo("ZS5011"));
        Assert.That(analysis.Diagnostics.Single().Message, Does.Contain("shout"));
        Assert.That(AnalyzerHarness.All(analysis.Definition!.Rules).Select(r => r.Target), Is.EqualTo(new[] { "Person", "Location", "StreetAddress" }));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenAConditionIsNotXPath_DropsTheContainerAndItsChildrenWithZS5012()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.bad-xpath.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Diagnostics.Single().Code, Is.EqualTo("ZS5012"));
        Assert.That(AnalyzerHarness.All(analysis.Definition!.Rules).Select(r => r.Target), Is.EqualTo(new[] { "Person", "FullName" }));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenReplyIsFencedHasProseAndSendsStatusOrigin_AcceptsItAndOverwritesThem()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.fenced.txt");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(client.Requests, Has.Count.EqualTo(1));
        var root = analysis.Definition!.Rules.Single();
        Assert.That(root.Id, Is.EqualTo("ai-person"));
        Assert.That(root.Status, Is.EqualTo(RuleStatus.Suggested));
        Assert.That(root.Origin, Is.EqualTo(RuleOrigin.Ai));
        Assert.That(root.Confidence, Is.EqualTo(1.0));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenProviderThrows_ReturnsZS5002WithoutRules()
    {
        // Arrange
        var client = new FakeChatClient(new HttpRequestException("connection refused"));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Null);
        Assert.That(analysis.Diagnostics.Single().Code, Is.EqualTo("ZS5002"));
        Assert.That(analysis.Diagnostics.Single().Message, Does.Contain("connection refused"));
        Assert.That(client.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenCancelled_Throws()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        // Act / Assert
        await Assert.CatchAsync<OperationCanceledException>(async () =>
            await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), cancellation.Token));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenSchemaIsLarge_WarnsZS5020()
    {
        // Arrange
        var wide = _h.Source with
        {
            Root = _h.Source.Root with
            {
                Children = [.. _h.Source.Root.Children, .. Enumerable.Range(0, 405).Select(i => _h.Source.Root.Children[0] with { Name = "X" + i, Path = "/Customer/X" + i })],
            },
        };
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(wide, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Diagnostics.Single(d => d.Code == "ZS5020").Severity, Is.EqualTo(Severity.Warning));
        Assert.That(analysis.Definition, Is.Not.Null);
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenLogIsGiven_WritesPromptVersionMessagesAndDiagnosticsButNoKey()
    {
        // Arrange
        var folder = Path.Combine(Path.GetTempPath(), "zoat-ailog-" + Guid.NewGuid().ToString("N"));
        var client = new FakeChatClient("garbage", Fixtures.Read("ai", "customer-to-person.hallucinated.json"));
        try
        {
            // Act
            await _h.Analyzer(client, new FolderAiRunLog(folder)).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

            // Assert
            var file = Directory.GetFiles(folder, "*.json").Single();
            var text = await File.ReadAllTextAsync(file);
            Assert.That(Path.GetFileName(file), Does.EndWith("mapping-analysis.v1.json"));
            Assert.That(text, Does.Contain("\"promptVersion\": \"mapping-analysis.v1\"").And.Contain("garbage").And.Contain("ZS5010"));
            Assert.That(Directory.GetFiles(folder, "*.tmp"), Is.Empty);
        }
        finally
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, true);
            }
        }
    }

    [Test]
    public void TestFunctionSignatures_WhenComparedWithTheValidator_ListEveryFunction()
    {
        // Arrange / Act
        var shown = PromptBuilder.FunctionSignatures.Keys;

        // Assert
        Assert.That(shown, Is.EquivalentTo(ZoatStudio.Mapping.MappingValidator.FunctionNames));
    }

    private const string PartOne = """
        { "rules": [ { "target": "Person", "node": "container", "context": "/Customer", "confidence": 0.9, "rationale": "r", "children": [
            { "target": "FullName", "node": "element", "confidence": 0.9, "rationale": "r", "value": { "kind": "path", "path": "FirstName" } } ] } ],
          "unmappedSource": [ { "path": "/Customer/@id", "reason": "x" } ], "unmappedTarget": [], "questions": [ "Is Address always present?" ] }
        """;

    private const string PartTwo = """
        { "rules": [ { "target": "Person", "node": "container", "context": "/Customer", "confidence": 0.9, "rationale": "r", "children": [
            { "target": "Location", "node": "container", "context": "Address", "confidence": 0.9, "rationale": "r", "children": [
              { "target": "StreetAddress", "node": "element", "confidence": 0.9, "rationale": "r", "value": { "kind": "path", "path": "Street" } },
              { "target": "CityName", "node": "element", "confidence": 0.9, "rationale": "r", "value": { "kind": "path", "path": "City" } } ] } ] } ],
          "unmappedSource": [], "unmappedTarget": [], "questions": [ "Is Address always present?", "Which city is meant?" ] }
        """;

    private MappingAnalyzer SmallBudget(FakeChatClient client, IAiRunLog? log = null) =>
        new(client, new ZoatStudio.Mapping.HandWrittenJsonSchemaValidator(), _h.Validator, log, false, maxRequestNodes: 3);

    [Test]
    public async Task TestAnalyzeAsync_WhenTargetIsLarge_AsksOncePerPartAndJoinsTheRules()
    {
        // Arrange
        var client = new FakeChatClient(PartOne, PartTwo);

        // Act
        var analysis = await SmallBudget(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(client.Requests, Has.Count.EqualTo(2));
        var first = client.Requests[0].Single(m => m.Role == ChatRole.User).Text;
        var second = client.Requests[1].Single(m => m.Role == ChatRole.User).Text;
        Assert.That(first, Does.Contain("FullName").And.Not.Contain("StreetAddress"));
        Assert.That(second, Does.Contain("StreetAddress").And.Not.Contain("FullName"));
        Assert.That(first, Does.Contain("FirstName").And.Contain("Orders"), "the whole source goes with every part");
        Assert.That(second, Does.Contain("FirstName").And.Contain("Orders"));
        Assert.That(first, Does.Contain("part 1 of 2"));
        Assert.That(second, Does.Contain("part 2 of 2"));

        var definition = analysis.Definition!;
        var person = definition.Rules.Single();
        Assert.That(person.Target, Is.EqualTo("Person"));
        Assert.That(person.Children!.Select(c => c.Target), Is.EqualTo(new[] { "FullName", "Location" }));
        Assert.That(AnalyzerHarness.All(definition.Rules).Select(r => r.Id).Distinct().Count(), Is.EqualTo(5));
        Assert.That(analysis.Questions, Is.EqualTo(new[] { "Is Address always present?", "Which city is meant?" }));
        Assert.That(definition.Unmapped.Source, Is.Empty, "a part cannot know what another part used");
        var info = analysis.Diagnostics.Single(d => d.Code == AiDiagnosticCodes.SplitAnalysis);
        Assert.That(info.Severity, Is.EqualTo(Severity.Info));
        Assert.That(_h.Validator.Validate(definition, _h.Source, _h.Target).Where(d => d.Severity == Severity.Error), Is.Empty);
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTargetIsSplit_ReportsEachPartBeforeItsRequest()
    {
        // Arrange
        var events = new List<string>();
        var client = new FakeChatClient(PartOne, PartTwo);
        var progress = new CallbackProgress<AnalysisProgress>(p => events.Add($"{p.Part}/{p.Parts} {p.Description} after {client.Requests.Count} request(s)"));

        // Act
        await SmallBudget(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options() with { Progress = progress }, CancellationToken.None);

        // Assert
        Assert.That(events, Is.EqualTo(new[] { "1/2 Person/FullName after 0 request(s)", "2/2 Person/Location/StreetAddress… after 1 request(s)" }));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTargetIsSmall_ReportsPartOneOfOne()
    {
        // Arrange
        var events = new List<AnalysisProgress>();
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options() with { Progress = new CallbackProgress<AnalysisProgress>(events.Add) }, CancellationToken.None);

        // Assert
        Assert.That(events.Select(e => (e.Part, e.Parts)), Is.EqualTo(new[] { (1, 1) }));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTargetIsSmall_UsesOneRequestAndNoSplitNote()
    {
        // Arrange
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(client.Requests, Has.Count.EqualTo(1));
        Assert.That(analysis.Diagnostics.Any(d => d.Code == AiDiagnosticCodes.SplitAnalysis), Is.False);
        Assert.That(client.Requests[0].Single(m => m.Role == ChatRole.User).Text, Does.Not.Contain("larger target schema"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenOnePartIsUnusable_KeepsTheOtherPartAndReportsWhichFailed()
    {
        // Arrange
        var client = new FakeChatClient(PartOne, "garbage", "still garbage");

        // Act
        var analysis = await SmallBudget(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        var error = analysis.Diagnostics.Single(d => d.Code == AiDiagnosticCodes.UnusableReply);
        Assert.That(error.Message, Does.Contain("part 2 of 2"));
        Assert.That(AnalyzerHarness.All(analysis.Definition!.Rules).Select(r => r.Target), Is.EqualTo(new[] { "Person", "FullName" }));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTheRequestTimesOut_ReturnsZS5002NotACancellation()
    {
        // Arrange
        var client = new FakeChatClient(new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout."));

        // Act
        var analysis = await _h.Analyzer(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Null);
        Assert.That(analysis.Diagnostics.Single(d => d.Code == AiDiagnosticCodes.ProviderFailed).Message, Does.Contain("timed out"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenProviderFailsOnALaterPart_ReturnsNoDefinition()
    {
        // Arrange
        var client = new FakeChatClient(PartOne, new HttpRequestException("down"));

        // Act
        var analysis = await SmallBudget(client).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(analysis.Definition, Is.Null);
        Assert.That(analysis.Diagnostics.Single(d => d.Code == AiDiagnosticCodes.ProviderFailed).Message, Does.Contain("part 2 of 2").And.Contain("down"));
    }

    [Test]
    public async Task TestAnalyzeAsync_WhenTargetIsSplit_LogsEveryRequest()
    {
        // Arrange
        var log = new RecordingLog();
        var client = new FakeChatClient(PartOne, PartTwo);

        // Act
        await SmallBudget(client, log).AnalyzeAsync(_h.Source, _h.Target, _h.Options(), CancellationToken.None);

        // Assert
        Assert.That(log.Runs, Has.Count.EqualTo(2));
        Assert.That(log.Runs.All(r => r.Diagnostics.Any(d => d.Contains("ZS5022"))), Is.True);
    }

    [Test]
    public void TestPartition_WhenNodeFits_ReturnsItWhole()
    {
        // Arrange
        var root = _h.Target.Root;

        // Act
        var pieces = MappingAnalyzer.Partition(root, 100);

        // Assert
        Assert.That(pieces, Has.Count.EqualTo(1));
        Assert.That(pieces[0], Is.SameAs(root));
    }

    [Test]
    public void TestPartition_WhenAChildIsTooBigAlone_CutsItAgainAndKeepsTheSpine()
    {
        // Arrange
        var root = _h.Target.Root;   // Person: FullName, Location (StreetAddress, CityName)

        // Act
        var pieces = MappingAnalyzer.Partition(root, 1);

        // Assert
        static IEnumerable<string> Leaves(ZoatStudio.Core.Schema.SchemaNode n) =>
            n.Children.Count == 0 ? [n.Path] : n.Children.SelectMany(Leaves);
        Assert.That(pieces.SelectMany(Leaves), Is.EqualTo(Leaves(root)));
        Assert.That(pieces.All(p => p.Name == "Person"), Is.True);
        Assert.That(pieces, Has.Count.EqualTo(3));
    }

    private sealed class RecordingLog : IAiRunLog
    {
        public List<AiRunRecord> Runs { get; } = [];

        public Task WriteAsync(AiRunRecord run, CancellationToken cancellationToken)
        {
            Runs.Add(run);
            return Task.CompletedTask;
        }
    }
}
