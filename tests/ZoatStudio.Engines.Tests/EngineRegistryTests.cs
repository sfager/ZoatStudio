using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Engines.Tests;

[TestFixture]
public class EngineRegistryTests
{
    [Test]
    public void TestResolve_WhenVersionIsOnePointZero_ReturnsTheBuiltInEngine()
    {
        // Arrange
        var registry = EngineRegistry.CreateDefault();

        // Act
        var (engine, problem) = registry.Resolve(XsltVersion.V1_0);

        // Assert
        Assert.That(problem, Is.Null);
        Assert.That(engine!.Name, Is.EqualTo("xslcompiledtransform"));
    }

    [Test]
    public void TestResolve_WhenVersionIsTwoPointZeroAndNoAdapter_ReturnsZS4001()
    {
        // Arrange
        var registry = EngineRegistry.CreateDefault();

        // Act
        var (engine, problem) = registry.Resolve(XsltVersion.V2_0);

        // Assert
        Assert.That(engine, Is.Null);
        Assert.That(problem!.Code, Is.EqualTo("ZS4001"));
        Assert.That(problem.Message, Does.Contain("2.0"));
    }

    [Test]
    public void TestResolve_WhenPreferredNameUnknown_FallsBackToTheFirstEngineForTheVersion()
    {
        // Arrange
        var registry = EngineRegistry.CreateDefault();

        // Act
        var (engine, _) = registry.Resolve(XsltVersion.V1_0, "saxon");

        // Assert
        Assert.That(engine!.Name, Is.EqualTo("xslcompiledtransform"));
    }
}
