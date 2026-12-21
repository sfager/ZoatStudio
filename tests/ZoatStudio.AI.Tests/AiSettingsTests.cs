namespace ZoatStudio.AI.Tests;

[TestFixture]
public class AiSettingsTests
{
    private string _folder = "";

    [SetUp]
    public void SetUp()
    {
        _folder = Path.Combine(Path.GetTempPath(), "zoat-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_folder);
    }

    [TearDown]
    public void TearDown() => Directory.Delete(_folder, true);

    private string Write(string json)
    {
        var path = Path.Combine(_folder, "settings.json");
        File.WriteAllText(path, json);
        return path;
    }

    [Test]
    public void TestLoad_WhenFileIsMissing_ReturnsOllamaAsTheDefault()
    {
        // Arrange
        var path = Path.Combine(_folder, "none.json");

        // Act
        var (settings, problem) = AiAppSettings.Load(path);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(settings.Resolve("default")!.Provider, Is.EqualTo("ollama"));
        Assert.That(settings.ConfidenceThreshold, Is.EqualTo(0.7));
    }

    [Test]
    public void TestLoad_WhenFileOverridesAProfile_MergesOverTheDefaults()
    {
        // Arrange
        var path = Write("""
            { "ai": { "defaultProfile": "work", "confidenceThreshold": 0.8,
              "profiles": { "work": { "provider": "openai", "model": "gpt-x", "apiKeyVariable": "WORK_KEY" },
                            "ollama": { "provider": "ollama", "model": "qwen3", "endpoint": "http://box:11434" } } } }
            """);

        // Act
        var (settings, problem) = AiAppSettings.Load(path);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(settings.Resolve("default")!.Model, Is.EqualTo("gpt-x"));
        Assert.That(settings.Resolve("ollama")!.Endpoint, Is.EqualTo("http://box:11434"));
        Assert.That(settings.Resolve("openai"), Is.Not.Null);
        Assert.That(settings.ConfidenceThreshold, Is.EqualTo(0.8));
    }

    [TestCase("{ not json")]
    [TestCase("""{ "ai": { "defaultProfile": "missing" } }""")]
    [TestCase("""{ "ai": { "apiKey": "sk-secret" } }""")]
    public void TestLoad_WhenFileIsWrong_ReturnsDefaultsAndAProblem(string json)
    {
        // Arrange
        var path = Write(json);

        // Act
        var (settings, problem) = AiAppSettings.Load(path);

        // Assert
        Assert.That(problem, Is.Not.Null);
        Assert.That(problem, Does.Not.Contain("sk-secret"));
        Assert.That(settings.DefaultProfile, Is.EqualTo("ollama"));
    }

    [Test]
    public void TestLoad_WhenProfileSetsResponseFormat_ReadsItAndDefaultsToJson()
    {
        // Arrange
        var path = Write("""{ "ai": { "profiles": { "ollama": { "provider": "ollama", "model": "m", "responseFormat": "schema" } } } }""");

        // Act
        var (settings, problem) = AiAppSettings.Load(path);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(settings.Resolve("ollama")!.UsesSchema, Is.True);
        Assert.That(settings.Resolve("openai")!.UsesSchema, Is.False);
    }

    [Test]
    public void TestLoad_WhenFileAlsoHasOtherSections_StillReadsTheAiProfiles()
    {
        // Arrange
        var path = Write("""
            { "recentProjects": [ "/a", "/b" ], "somethingNew": { "x": 1 },
              "ai": { "defaultProfile": "work", "profiles": { "work": { "provider": "openai", "model": "gpt-x", "apiKeyVariable": "WORK_KEY" } } } }
            """);

        // Act
        var (settings, problem) = AiAppSettings.Load(path);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(settings.Resolve("default")!.Model, Is.EqualTo("gpt-x"));
    }

    [Test]
    public void TestResolve_WhenProfileIsUnknown_ReturnsNull()
    {
        // Arrange
        var settings = AiAppSettings.Defaults;

        // Act
        var profile = settings.Resolve("nope");

        // Assert
        Assert.That(profile, Is.Null);
    }
}
