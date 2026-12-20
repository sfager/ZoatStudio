using ZoatStudio.Core.Abstractions;

namespace ZoatStudio.Mapping;

/// <summary>
/// Picks the JSON Schema validator by name. Composition roots pass in the validators their build includes, so a build that
/// leaves out JsonSchema.Net simply never offers it. The environment variable is ZOATSTUDIO_SCHEMA_VALIDATOR.
/// </summary>
public static class SchemaValidatorSelector
{
    public const string EnvironmentVariable = "ZOATSTUDIO_SCHEMA_VALIDATOR";
    public const string DefaultName = "jsonschemanet";

    /// <returns>The chosen validator, or null with an explanation of the available names.</returns>
    public static IJsonSchemaValidator? Select(IReadOnlyList<IJsonSchemaValidator> available, string? requested, out string? problem)
    {
        problem = null;
        var wanted = string.IsNullOrWhiteSpace(requested) ? DefaultName : requested.Trim();
        var match = available.FirstOrDefault(v => string.Equals(v.Name, wanted, StringComparison.OrdinalIgnoreCase));
        if (match is not null)
        {
            return match;
        }
        if (string.IsNullOrWhiteSpace(requested) && available.Count > 0)
        {
            // The default is not part of this build (it was left out on purpose); use what is there.
            return available[0];
        }
        problem = $"No JSON Schema validator named '{wanted}' in this build. Available: {string.Join(", ", available.Select(v => v.Name))}.";
        return null;
    }
}
