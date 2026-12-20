using Microsoft.Extensions.AI;
using ZoatStudio.AI.Providers;

namespace ZoatStudio.AI.Tests;

[TestFixture]
public class ChatClientFactoryTests
{
    private const string KeyVariable = "ZOATSTUDIO_TEST_OPENAI_KEY";

    [TearDown]
    public void TearDown() => Environment.SetEnvironmentVariable(KeyVariable, null);

    [Test]
    public void TestCreate_WhenProviderIsOllama_ReturnsAUsableChatClientWithoutCallingTheNetwork()
    {
        // Arrange
        var profile = new AiProviderProfile("ollama", "llama3.1", "http://localhost:11434");

        // Act
        using var client = ChatClientFactory.Create(profile, out var problem);
        var metadata = client?.GetService<ChatClientMetadata>();

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(client, Is.Not.Null);
        Assert.That(metadata?.DefaultModelId, Is.EqualTo("llama3.1"));
    }

    [Test]
    public void TestCreate_WhenProviderIsOpenAiAndKeyIsSet_ReturnsAUsableChatClientWithoutCallingTheNetwork()
    {
        // Arrange
        Environment.SetEnvironmentVariable(KeyVariable, "sk-test-not-real");
        var profile = new AiProviderProfile("openai", "gpt-4o-mini", null, KeyVariable);

        // Act
        using var client = ChatClientFactory.Create(profile, out var problem);
        var metadata = client?.GetService<ChatClientMetadata>();

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(metadata?.DefaultModelId, Is.EqualTo("gpt-4o-mini"));
    }

    [Test]
    public void TestCreate_WhenOpenAiKeyIsMissing_ReturnsAMessageThatNamesTheVariableNotTheKey()
    {
        // Arrange
        var profile = new AiProviderProfile("openai", "gpt-4o-mini", null, KeyVariable);

        // Act
        var client = ChatClientFactory.Create(profile, out var problem);

        // Assert
        Assert.That(client, Is.Null);
        Assert.That(problem, Does.Contain(KeyVariable));
    }

    [TestCase("ollama", "not a url")]
    [TestCase("nonsense", null)]
    public void TestCreate_WhenProfileIsInvalid_ReturnsAProblem(string provider, string? endpoint)
    {
        // Arrange
        var profile = new AiProviderProfile(provider, "m", endpoint);

        // Act
        var client = ChatClientFactory.Create(profile, out var problem);

        // Assert
        Assert.That(client, Is.Null);
        Assert.That(problem, Is.Not.Null.And.Not.Empty);
    }
}
