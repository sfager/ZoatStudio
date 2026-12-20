using System.Xml.Linq;
using ZoatStudio.Core;

namespace ZoatStudio.Integration.Tests.Architecture;

/// <summary>
/// Enforces the rule that ZoatStudio.Core references nothing else in the solution and no packages.
/// </summary>
[TestFixture]
public class CoreDependencyTests
{
    private const string CoreProjectPath = "src/ZoatStudio.Core/ZoatStudio.Core.csproj";

    [Test]
    public void TestCoreAssemblyReferences_WhenLoaded_ContainNoOtherZoatStudioAssembly()
    {
        // Arrange
        var coreAssembly = CoreAssembly.Assembly;

        // Act
        var solutionReferences = coreAssembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => name.StartsWith("ZoatStudio.", StringComparison.Ordinal))
            .ToList();

        // Assert
        Assert.That(solutionReferences, Is.Empty);
    }

    [Test]
    public void TestCoreProjectFile_WhenParsed_HasNoProjectReferences()
    {
        // Arrange
        var project = LoadCoreProject();

        // Act
        var projectReferences = project.Descendants("ProjectReference").ToList();

        // Assert
        Assert.That(projectReferences, Is.Empty);
    }

    [Test]
    public void TestCoreProjectFile_WhenParsed_HasNoPackageReferences()
    {
        // Arrange
        var project = LoadCoreProject();

        // Act
        var packageReferences = project.Descendants("PackageReference").ToList();

        // Assert
        Assert.That(packageReferences, Is.Empty);
    }

    [Test]
    public void TestCoreAssemblyReferences_WhenLoaded_ContainNoMicrosoftExtensionsAssembly()
    {
        // Arrange
        var coreAssembly = CoreAssembly.Assembly;

        // Act
        var extensions = coreAssembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => name.StartsWith("Microsoft.Extensions.", StringComparison.Ordinal))
            .ToList();

        // Assert
        Assert.That(extensions, Is.Empty);
    }

    [Test]
    public void TestAiProject_WhenParsed_ReferencesOnlyTheChatAbstractionPackage()
    {
        // Arrange
        var project = XDocument.Load(Path.Combine(FindRepositoryRoot(), "src/ZoatStudio.AI/ZoatStudio.AI.csproj"));

        // Act
        var packages = project.Descendants("PackageReference").Select(p => (string?)p.Attribute("Include")).ToList();
        var projects = project.Descendants("ProjectReference").Select(p => Path.GetFileNameWithoutExtension((string?)p.Attribute("Include"))).ToList();

        // Assert
        Assert.That(packages, Is.EqualTo(new[] { "Microsoft.Extensions.AI" }));
        Assert.That(projects, Is.SubsetOf(new[] { "ZoatStudio.Core", "ZoatStudio.Schema", "ZoatStudio.Mapping" }));
    }

    [Test]
    public void TestAiAssembly_WhenLoaded_DoesNotReferenceAnyProviderSdk()
    {
        // Arrange
        var assembly = typeof(ZoatStudio.AI.AiAppSettings).Assembly;

        // Act
        var providers = assembly.GetReferencedAssemblies()
            .Select(reference => reference.Name ?? string.Empty)
            .Where(name => name.StartsWith("OllamaSharp", StringComparison.Ordinal) || name.StartsWith("OpenAI", StringComparison.Ordinal))
            .ToList();

        // Assert
        Assert.That(providers, Is.Empty);
    }

    private static XDocument LoadCoreProject()
    {
        var root = FindRepositoryRoot();
        return XDocument.Load(Path.Combine(root, CoreProjectPath));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "ZoatStudio.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName
            ?? throw new InvalidOperationException("ZoatStudio.slnx was not found above the test directory.");
    }
}
