using Microsoft.Extensions.AI;
using ZoatStudio.Cli.Commands;

namespace ZoatStudio.Integration.Tests.Scenarios;

/// <summary>analyze --map against a temporary copy of the sample project, with a fake chat client. No live model is called.</summary>
[TestFixture]
public class AnalyzeMapCommandTests
{
    private string _folder = "";
    private string _settings = "";

    private string MappingFile => Path.Combine(_folder, "mappings", "customer-to-person.mapping.json");

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-analyze-" + Guid.NewGuid().ToString("N"));
        CopyDirectory(Fixtures.Path("projects", "customer-integration"), _folder);
        _settings = Path.Combine(_folder, "no-such-settings.json");
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private static AnalyzeMapCommand.ClientFactory Fake(FakeChatClient client) =>
        (ZoatStudio.AI.AiProviderProfile _, out string? problem) =>
        {
            problem = null;
            return client;
        };

    [Test]
    public async Task TestAnalyzeMap_WhenReplyIsValid_WritesSuggestedRulesLogsTheRunAndKeepsApprovedRules()
    {
        // Arrange
        var before = await File.ReadAllTextAsync(MappingFile);
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");
        var output = new StringWriter();
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", ["Names are never empty"], null, output, error, CancellationToken.None, Fake(client), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(0), error.ToString());
        var after = await File.ReadAllTextAsync(MappingFile);
        Assert.That(after, Is.Not.EqualTo(before));
        Assert.That(after, Does.Contain("\"id\": \"ai-person-location-cityname\"").And.Contain("\"status\": \"suggested\""));
        Assert.That(after, Does.Contain("\"id\": \"r-fullname\"").And.Contain("\"id\": \"r-street\""));
        Assert.That(output.ToString(), Does.Contain("Wrote 1 suggested rule(s)").And.Contain("Review these first").And.Contain("CityName").And.Contain("Is Address always present?"));
        Assert.That(Directory.GetFiles(Path.Combine(_folder, ".zoatstudio", "ai-log"), "*mapping-analysis.v1.json"), Has.Length.EqualTo(1));
        Assert.That(client.Requests.Single().Last().Text, Does.Contain("- Names are never empty"));
        Assert.That(client.Requests.Single().Last().Text, Does.Contain("John"));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenRunTwiceWithTheSameReply_LeavesTheFileUnchangedTheSecondTime()
    {
        // Arrange
        await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, TextWriter.Null, CancellationToken.None,
            Fake(FakeChatClient.FromFixtures("customer-to-person.valid.json")), _settings);
        var first = await File.ReadAllTextAsync(MappingFile);

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, TextWriter.Null, CancellationToken.None,
            Fake(FakeChatClient.FromFixtures("customer-to-person.valid.json")), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(0));
        Assert.That(await File.ReadAllTextAsync(MappingFile), Is.EqualTo(first));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenSampleValuesAreNotShared_SendsNone()
    {
        // Arrange
        var manifest = Path.Combine(_folder, "CustomerIntegration.zoatstudio.json");
        await File.WriteAllTextAsync(manifest, (await File.ReadAllTextAsync(manifest)).Replace("\"shareSampleValues\": true", "\"shareSampleValues\": false"));
        var client = FakeChatClient.FromFixtures("customer-to-person.valid.json");

        // Act
        await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, TextWriter.Null, CancellationToken.None, Fake(client), _settings);

        // Assert
        var sent = string.Join("\n", client.Requests.Single().Select(m => m.Text));
        Assert.That(sent, Does.Contain("FirstName"));
        Assert.That(sent, Does.Not.Contain("John"));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenProviderFails_ExitsOneAndLeavesTheMappingUntouched()
    {
        // Arrange
        var before = await File.ReadAllBytesAsync(MappingFile);
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, error, CancellationToken.None,
            Fake(new FakeChatClient(new HttpRequestException("connection refused"))), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS5002").And.Contain("connection refused"));
        Assert.That(await File.ReadAllBytesAsync(MappingFile), Is.EqualTo(before));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenReplyIsUnusableTwice_ReportsZS5001AndWritesNothing()
    {
        // Arrange
        var before = await File.ReadAllBytesAsync(MappingFile);
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, error, CancellationToken.None,
            Fake(new FakeChatClient("sorry", "still sorry")), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS5001").And.Contain("No rules were written."));
        Assert.That(await File.ReadAllBytesAsync(MappingFile), Is.EqualTo(before));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenProfileIsUnknown_ReportsZS5003()
    {
        // Arrange
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], "nope", TextWriter.Null, error, CancellationToken.None,
            Fake(new FakeChatClient()), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZS5003").And.Contain("nope"));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenOpenAiKeyIsMissing_NamesTheVariableAndNeverCallsAModel()
    {
        // Arrange
        Environment.SetEnvironmentVariable("ZOATSTUDIO_TEST_MISSING_KEY", null);
        await File.WriteAllTextAsync(_settings, """{ "ai": { "defaultProfile": "cloud", "profiles": { "cloud": { "provider": "openai", "model": "gpt-x", "apiKeyVariable": "ZOATSTUDIO_TEST_MISSING_KEY" } } } }""");
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "customer-to-person", [], null, TextWriter.Null, error, CancellationToken.None, null, _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("ZOATSTUDIO_TEST_MISSING_KEY"));
    }

    [Test]
    public async Task TestAnalyzeMap_WhenMappingIsUnknown_ListsTheAvailableOnes()
    {
        // Arrange
        var error = new StringWriter();

        // Act
        var exit = await AnalyzeMapCommand.RunAsync(_folder, "missing", [], null, TextWriter.Null, error, CancellationToken.None, Fake(new FakeChatClient()), _settings);

        // Assert
        Assert.That(exit, Is.EqualTo(1));
        Assert.That(error.ToString(), Does.Contain("customer-to-person"));
    }

    [Test]
    public async Task TestAnalyze_WhenUsedWithFilesAsBefore_StillPrintsTheOutline()
    {
        // Arrange
        var output = new StringWriter();

        // Act
        var exit = AnalyzeCommand.Run([Path.Combine(_folder, "schemas", "customer.xsd")], null, true, output, TextWriter.Null);

        // Assert
        Assert.That(exit, Is.EqualTo(0));
        Assert.That(output.ToString(), Does.Contain("/Customer"));
    }

    private static void CopyDirectory(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from))
        {
            File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        }
        foreach (var directory in Directory.GetDirectories(from))
        {
            CopyDirectory(directory, Path.Combine(to, Path.GetFileName(directory)));
        }
    }
}
