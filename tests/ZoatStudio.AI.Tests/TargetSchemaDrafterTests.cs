using Microsoft.Extensions.AI;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Schema;

namespace ZoatStudio.AI.Tests;

[TestFixture]
public class TargetSchemaDrafterTests
{
    private readonly AnalyzerHarness _h = new();

    private const string Good = "<Invoice><Number>INV-1</Number><Line><Sku>A</Sku><Qty>2</Qty></Line><Line><Sku>B</Sku><Qty>1</Qty></Line></Invoice>";

    [Test]
    public async Task TestDraftAsync_WhenReplyIsValidXml_ReturnsTheXmlAndAnAiDraftModel()
    {
        // Arrange
        var client = new FakeChatClient(Good);

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("An invoice with a number and lines", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Diagnostics, Is.Empty);
        Assert.That(draft.Xml, Is.EqualTo(Good));
        Assert.That(draft.Model!.Origin, Is.EqualTo(SchemaOrigin.AiDraft));
        Assert.That(draft.Model.Root.Name, Is.EqualTo("Invoice"));
        Assert.That(draft.Model.Root.Children.Single(c => c.Name == "Line").MaxOccurs, Is.Null);
        Assert.That(draft.PromptVersion, Is.EqualTo("target-draft.v1"));
    }

    [Test]
    public async Task TestDraftAsync_WhenCalled_SendsTheDescriptionAndTheSourceOutlineWithoutSampleValues()
    {
        // Arrange
        var client = new FakeChatClient(Good);
        var sampleValue = _h.Source.Root.Children.First(c => c.Name == "FirstName").SampleValues[0];

        // Act
        await new TargetSchemaDrafter(client).DraftAsync("An invoice with a number and lines", _h.Source, CancellationToken.None);

        // Assert
        var request = client.Requests.Single();
        Assert.That(request[1].Text, Does.Contain("An invoice with a number and lines").And.Contain("FirstName"));
        Assert.That(request[1].Text, Does.Not.Contain(sampleValue));
        Assert.That(request[1].Text, Does.Not.Contain("{{"));
    }

    [Test]
    public async Task TestDraftAsync_WhenReplyIsFencedWithProse_ExtractsTheDocument()
    {
        // Arrange
        var client = new FakeChatClient("Here you go:\n```xml\n" + Good + "\n```\nHope that helps <3");

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("x", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Xml, Is.EqualTo(Good));
        Assert.That(client.Requests, Has.Count.EqualTo(1));
    }

    [Test]
    public async Task TestDraftAsync_WhenReplyHasADoctype_RefusesItAndAsksOnceMore()
    {
        // Arrange
        const string evil = "<?xml version=\"1.0\"?><!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>";
        var client = new FakeChatClient(evil, evil);

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("x", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Xml, Is.Null);
        Assert.That(draft.Model, Is.Null);
        Assert.That(draft.Diagnostics.Single().Code, Is.EqualTo("ZS5004"));
        Assert.That(draft.Diagnostics.Single().Message, Does.Contain("DOCTYPE"));
        Assert.That(client.Requests, Has.Count.EqualTo(2));
        Assert.That(client.Requests[1][^1].Text, Does.Contain("DOCTYPE"));
    }

    [Test]
    public async Task TestDraftAsync_WhenFirstReplyIsBrokenAndSecondIsGood_RepairsOnce()
    {
        // Arrange
        var client = new FakeChatClient("<Invoice><Number>1</Invoice>", Good);

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("x", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Xml, Is.EqualTo(Good));
        Assert.That(client.Requests[1][^1].Text, Does.Contain("not well-formed"));
    }

    [Test]
    public async Task TestDraftAsync_WhenReplyHasTwoRootElements_IsRefused()
    {
        // Arrange
        var client = new FakeChatClient("<a/><b/>", "<a/><b/>");

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("x", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Diagnostics.Single().Code, Is.EqualTo("ZS5004"));
    }

    [Test]
    public async Task TestDraftAsync_WhenTheRequestTimesOut_ReturnsZS5002NotACancellation()
    {
        // Arrange
        var client = new FakeChatClient(new TaskCanceledException("timeout"));

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("An invoice", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Xml, Is.Null);
        Assert.That(draft.Diagnostics.Single(d => d.Code == AiDiagnosticCodes.ProviderFailed).Message, Does.Contain("timed out"));
    }

    [Test]
    public async Task TestDraftAsync_WhenProviderThrows_ReturnsZS5002()
    {
        // Arrange
        var client = new FakeChatClient(new HttpRequestException("down"));

        // Act
        var draft = await new TargetSchemaDrafter(client).DraftAsync("x", null, CancellationToken.None);

        // Assert
        Assert.That(draft.Diagnostics.Single().Code, Is.EqualTo("ZS5002"));
        Assert.That(draft.Diagnostics.Single().Severity, Is.EqualTo(Severity.Error));
    }
}
