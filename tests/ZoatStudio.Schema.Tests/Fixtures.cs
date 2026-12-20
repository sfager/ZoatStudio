namespace ZoatStudio.Schema.Tests;

/// <summary>Finds the shared fixtures and compares output with golden files.</summary>
internal static class Fixtures
{
    private static readonly Lazy<string> Root = new(FindFixtureRoot);

    public static string Path(params string[] parts) => System.IO.Path.Combine([Root.Value, .. parts]);

    public static string Read(params string[] parts) => File.ReadAllText(Path(parts));

    /// <summary>Compares with the golden file. On a difference writes *.actual next to it; ZOATSTUDIO_UPDATE_GOLDEN=1 accepts the change.</summary>
    public static void AssertGolden(string actual, params string[] parts)
    {
        var golden = Path(parts);
        var normalised = actual.Replace("\r\n", "\n");
        if (Environment.GetEnvironmentVariable("ZOATSTUDIO_UPDATE_GOLDEN") == "1")
        {
            File.WriteAllText(golden, normalised);
            return;
        }
        var expected = File.Exists(golden) ? File.ReadAllText(golden).Replace("\r\n", "\n") : null;
        if (expected != normalised)
        {
            File.WriteAllText(golden + ".actual", normalised);
        }
        Assert.That(normalised, Is.EqualTo(expected), $"Golden file differs: {golden}. See the .actual file next to it.");
    }

    private static string FindFixtureRoot()
    {
        for (var directory = new DirectoryInfo(TestContext.CurrentContext.TestDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(System.IO.Path.Combine(directory.FullName, "ZoatStudio.slnx")))
            {
                return System.IO.Path.Combine(directory.FullName, "tests", "Fixtures");
            }
        }
        throw new InvalidOperationException("ZoatStudio.slnx was not found above the test directory.");
    }
}
