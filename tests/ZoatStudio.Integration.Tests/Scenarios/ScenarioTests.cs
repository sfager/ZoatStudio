using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Integration.Tests.Scenarios;

[TestFixture]
public class ScenarioTests
{
    private static IEnumerable<string> Scenarios() => ScenarioRun.Names();

    [TestCaseSource(nameof(Scenarios))]
    public async Task TestScenario_WhenRun_ProducesTheExpectedOutput(string name)
    {
        // Arrange
        var scenario = ScenarioRun.Load(name);

        // Act
        var run = await scenario.RunAsync();

        // Assert
        Assert.That(scenario.Generation.Xslt, Is.Not.Null, scenario.Describe());
        Assert.That(run.CompileDiagnostics, Is.Empty);
        var diagnostics = string.Join("\n", run.Cases.SelectMany(c => c.Diagnostics).Select(d => $"{d.Code} {d.Message}"));
        Assert.That(run.Cases.All(c => c.Passed), Is.True, diagnostics + "\n" + run.Cases[0].Output);
    }

    [TestCaseSource(nameof(Scenarios))]
    public void TestScenario_WhenGenerated_MatchesTheGoldenXslt(string name)
    {
        // Arrange
        var scenario = ScenarioRun.Load(name);

        // Act
        var xslt = scenario.Generation.Xslt;

        // Assert
        Assert.That(xslt, Is.Not.Null, scenario.Describe());
        Fixtures.AssertGolden(xslt!, "scenarios", name, "expected.v1.xslt");
    }

    [TestCaseSource(nameof(Scenarios))]
    public void TestScenario_WhenGeneratedTwice_GivesIdenticalBytes(string name)
    {
        // Arrange
        var first = ScenarioRun.Load(name).Generation.Xslt;

        // Act
        var second = ScenarioRun.Load(name).Generation.Xslt;

        // Assert
        Assert.That(second, Is.EqualTo(first));
        Assert.That(first, Does.Not.Contain("\r"));
    }

    [Test]
    public void TestScenario_WhenEveryFixtureFolderChecked_HasMappingGoldenXsltAndExpectedOutput()
    {
        // Arrange
        var required = new[] { "mapping.json", "expected.v1.xslt", "expected-output.xml" };

        // Act
        var missing = Scenarios()
            .SelectMany(name => required.Where(file => !File.Exists(Fixtures.Path("scenarios", name, file))).Select(file => $"{name}/{file}"))
            .ToList();

        // Assert
        Assert.That(missing, Is.Empty);
        Assert.That(Scenarios().Count(), Is.EqualTo(12));
    }

    [TestCaseSource(nameof(Scenarios))]
    public void TestScenario_WhenGenerated_EveryRuleLineRangeStartsAtItsTraceComment(string name)
    {
        // Arrange
        var scenario = ScenarioRun.Load(name);
        var lines = scenario.Generation.Xslt!.Split('\n');

        // Act
        var wrong = scenario.Generation.RuleLines
            .Where(r => !lines[r.Value.Start - 1].Contains($"rule {r.Key}", StringComparison.Ordinal)
                || r.Value.End < r.Value.Start || r.Value.End > lines.Length)
            .Select(r => r.Key)
            .ToList();

        // Assert
        Assert.That(wrong, Is.Empty);
        Assert.That(scenario.Generation.RuleLines, Is.Not.Empty);
    }

    [TestCaseSource(nameof(Scenarios))]
    public void TestScenario_WhenGenerated_HasNoErrorDiagnostics(string name)
    {
        // Arrange
        var scenario = ScenarioRun.Load(name);

        // Act
        var errors = scenario.Generation.Diagnostics.Where(d => d.Severity == Severity.Error).ToList();

        // Assert
        Assert.That(errors, Is.Empty, scenario.Describe());
    }

    [Test]
    public async Task TestScenario_WhenOptionalSourceFeedsRequiredTarget_WarnsZS3010AndStillRuns()
    {
        // Arrange
        var scenario = ScenarioRun.Load("optional-required");

        // Act
        var minimal = await scenario.RunAsync();
        var full = await scenario.RunAsync("source-full.xml", "expected-output-full.xml");

        // Assert
        var warning = scenario.Generation.Diagnostics.Single(d => d.Code == "ZS3010");
        Assert.That(warning.Severity, Is.EqualTo(Severity.Warning));
        Assert.That(warning.Location?.RuleId, Is.EqualTo("r-reference"));
        Assert.That(scenario.Generation.Xslt, Does.Contain("<xsl:if test=\"Note\">"));
        Assert.That(scenario.Generation.Xslt, Does.Not.Contain("<xsl:if test=\"Ref\">"));
        Assert.That(minimal.Passed, Is.True, string.Join("; ", minimal.Cases[0].Diagnostics.Select(d => d.Message)));
        Assert.That(full.Passed, Is.True, string.Join("; ", full.Cases[0].Diagnostics.Select(d => d.Message)));
    }

    [Test]
    public void TestScenario_WhenSuggestedRulesRequested_GeneratesThemAndWarnsZS3005()
    {
        // Arrange
        var approvedOnly = ScenarioRun.Load("nested-restructure");

        // Act
        var withSuggested = ScenarioRun.Load("nested-restructure", includeSuggested: true);

        // Assert
        Assert.That(approvedOnly.Generation.Xslt, Does.Contain("rule r-city skipped: suggested"));
        Assert.That(approvedOnly.Generation.Xslt, Does.Not.Contain("<CityName>"));
        Assert.That(approvedOnly.Generation.Diagnostics, Is.Empty);
        Assert.That(withSuggested.Generation.Xslt, Does.Contain("<CityName>"));
        Assert.That(withSuggested.Generation.Diagnostics.Single().Code, Is.EqualTo("ZS3005"));
        Assert.That(withSuggested.Generation.Diagnostics.Single().Location?.RuleId, Is.EqualTo("r-city"));
    }

    [Test]
    public void TestScenario_WhenRuleHasOverride_FragmentReplacesTemplateAndSurvivesRegeneration()
    {
        // Arrange
        var original = ScenarioRun.Load("override");
        var edited = original.Definition with
        {
            Rules = [original.Definition.Rules[0] with { Children = [.. original.Definition.Rules[0].Children!, new MappingRule("r-extra", "Name", RuleNode.Element, Value: new ConstExpr("x"), Status: RuleStatus.Rejected)] }],
        };

        // Act
        var regenerated = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(edited, original.Source, original.Target, new ZoatStudio.Core.Abstractions.GenerationOptions());

        // Assert
        foreach (var xslt in new[] { original.Generation.Xslt!, regenerated.Xslt! })
        {
            Assert.That(xslt, Does.Contain("<Badge>*<xsl:value-of select=\"Tier\" />*</Badge>"));
            Assert.That(xslt, Does.Not.Contain("rule r-level"));
        }
        Assert.That(original.Generation.RuleLines.ContainsKey("r-details"), Is.True);
        Assert.That(original.Generation.RuleLines.ContainsKey("r-level"), Is.False);
    }

    [TestCaseSource(typeof(ScenarioRun), nameof(ScenarioRun.Names))]
    public async Task TestScenario_WhenEveryTemplateIsOverriddenWithItsOwnGeneratedText_TheOutputIsUnchanged(string name)
    {
        // Arrange
        var original = ScenarioRun.Load(name);
        var definition = original.Definition with { Overrides = [] };
        var ruleIds = ZoatStudio.Mapping.RuleIds.All(original.Definition.Rules)
            .Where(r => r.Node is ZoatStudio.Core.Mapping.RuleNode.Container or ZoatStudio.Core.Mapping.RuleNode.Repeat && original.Generation.RuleLines.ContainsKey(r.Id))
            .Select(r => r.Id).ToList();
        var plain = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(definition, original.Source, original.Target, new ZoatStudio.Core.Abstractions.GenerationOptions(false, "mapping.json"));
        var expected = await (original with { Definition = definition, Generation = plain }).RunAsync();

        // Act
        var overridden = definition;
        foreach (var id in ruleIds)
        {
            var (xslt, problem) = ZoatStudio.Mapping.RuleOverrides.GeneratedTemplate(plain.Xslt!, definition, id);
            Assert.That(problem, Is.Null, id);
            var edit = ZoatStudio.Mapping.RuleOverrides.Set(overridden, id, xslt!, DateTimeOffset.UnixEpoch);
            Assert.That(edit.Succeeded, Is.True, $"{id}: {edit.Problem?.Message}");
            overridden = edit.Definition;
        }
        var generation = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(overridden, original.Source, original.Target, new ZoatStudio.Core.Abstractions.GenerationOptions(false, "mapping.json"));
        var result = await (original with { Definition = overridden, Generation = generation }).RunAsync();

        // Assert
        Assert.That(ruleIds, Is.Not.Empty);
        Assert.That(generation.Diagnostics.Where(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error), Is.Empty);
        Assert.That(result.Cases.Single().Output, Is.EqualTo(expected.Cases.Single().Output));
        Assert.That(result.Cases.Single().Passed, Is.EqualTo(expected.Cases.Single().Passed));
    }

    [Test]
    public void TestScenario_WhenAnAiRunMergesIntoARuleWithAnOverride_TheOverrideSurvivesAndIsGenerated()
    {
        // Arrange
        var original = ScenarioRun.Load("override");
        var suggested = original.Definition with
        {
            Rules = [original.Definition.Rules[0] with { Children = [.. original.Definition.Rules[0].Children!.Select(c => c.Id == "r-details" ? c with { Status = RuleStatus.Suggested, Origin = RuleOrigin.Ai } : c)] }],
        };
        var proposal = new MappingRule("ai-person", "Person", RuleNode.Container, RuleStatus.Suggested, RuleOrigin.Ai, Context: "/Customer", Children:
        [
            new MappingRule("ai-details", "Details", RuleNode.Container, RuleStatus.Suggested, RuleOrigin.Ai, Context: ".", Children: [new MappingRule("ai-level", "Level", RuleNode.Element, RuleStatus.Suggested, RuleOrigin.Ai, Value: new ConstExpr("AI"))]),
        ]);

        // Act
        var merged = ZoatStudio.AI.MappingMerger.Merge(suggested, [proposal], [], [], original.Target);
        var generation = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(merged, original.Source, original.Target, new ZoatStudio.Core.Abstractions.GenerationOptions(IncludeSuggested: true));

        // Assert
        Assert.That(merged.Overrides, Is.EqualTo(original.Definition.Overrides));
        Assert.That(generation.Xslt, Is.Not.Null, string.Join("; ", generation.Diagnostics.Select(d => d.Message)));
        Assert.That(generation.Xslt, Does.Contain("<Badge>*<xsl:value-of select=\"Tier\" />*</Badge>"));
        Assert.That(generation.Xslt, Does.Not.Contain("<Level>AI</Level>"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public async Task TestScenario_WhenOverrideDoesNotCompile_TheErrorPointsToTheOverriddenRule(bool traceComments)
    {
        // Arrange
        var original = ScenarioRun.Load("override");
        var broken = original.Definition with
        {
            Output = original.Definition.Output with { TraceComments = traceComments },
            Overrides = [original.Definition.Overrides[0] with { Xslt = original.Definition.Overrides[0].Xslt.Replace("select=\"Tier\"/>*", "select=\"Tier[\"/>*") }],
        };
        var generation = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(broken, original.Source, original.Target, new ZoatStudio.Core.Abstractions.GenerationOptions());
        var run = original with { Definition = broken, Generation = generation };

        // Act
        var result = await run.RunAsync();

        // Assert
        Assert.That(generation.Xslt, Is.Not.Null, string.Join("; ", generation.Diagnostics.Select(d => d.Message)));
        var range = generation.RuleLines["r-details"];
        Assert.That(range.Length, Is.GreaterThan(1), "the override occupies several lines of the stylesheet");
        var error = result.CompileDiagnostics.Single(d => d.Severity == ZoatStudio.Core.Diagnostics.Severity.Error);
        Assert.That(error.Code, Is.EqualTo("ZS4002"));
        Assert.That(error.Location?.RuleId, Is.EqualTo("r-details"), $"line {error.Location?.Line}, range {range}");
    }

    [Test]
    public void TestGenerate_WhenMappingHasValidationErrors_ReturnsNoXslt()
    {
        // Arrange
        var scenario = ScenarioRun.Load("flat-rename");
        var broken = scenario.Definition with
        {
            Rules = [scenario.Definition.Rules[0] with { Children = [new MappingRule("r-bad", "Nope", RuleNode.Element, Value: new PathExpr("Missing"))] }],
        };

        // Act
        var result = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(broken, scenario.Source, scenario.Target, new ZoatStudio.Core.Abstractions.GenerationOptions());

        // Assert
        Assert.That(result.Xslt, Is.Null);
        Assert.That(result.Diagnostics.Select(d => d.Code), Does.Contain("ZS2024").And.Contain("ZS2025"));
    }

    [Test]
    public void TestGenerate_WhenXsltTwoRequested_ReturnsZS3002()
    {
        // Arrange
        var scenario = ScenarioRun.Load("flat-rename");
        var v2 = scenario.Definition with { Output = scenario.Definition.Output with { XsltVersion = XsltVersion.V2_0 } };

        // Act
        var result = new ZoatStudio.Generator.XsltGenerator(new ZoatStudio.Mapping.MappingValidator())
            .Generate(v2, scenario.Source, scenario.Target, new ZoatStudio.Core.Abstractions.GenerationOptions());

        // Assert
        Assert.That(result.Xslt, Is.Null);
        Assert.That(result.Diagnostics.Select(d => d.Code), Does.Contain("ZS3002"));
    }
}
