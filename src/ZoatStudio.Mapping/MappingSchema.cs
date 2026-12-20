using System.Reflection;

namespace ZoatStudio.Mapping;

/// <summary>The embedded copy of schemas/mapping-definition.schema.json.</summary>
public static class MappingSchema
{
    private static readonly Lazy<string> Text = new(Load);

    public static string Json => Text.Value;

    private static string Load()
    {
        using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("mapping-definition.schema.json")
            ?? throw new InvalidOperationException("The mapping schema is not embedded in ZoatStudio.Mapping.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
