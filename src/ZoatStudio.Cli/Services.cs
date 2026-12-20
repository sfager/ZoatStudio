using ZoatStudio.Core.Abstractions;
using ZoatStudio.Mapping;

namespace ZoatStudio.Cli;

/// <summary>Wires the services the commands share.</summary>
internal static class Services
{
    public static IReadOnlyList<IJsonSchemaValidator> SchemaValidators { get; } =
    [
#if ZOATSTUDIO_JSONSCHEMANET
        new ZoatStudio.Mapping.JsonSchemaNet.JsonSchemaNetValidator(),
#endif
        new HandWrittenJsonSchemaValidator(),
    ];

    public static MappingSerializer? CreateSerializer(TextWriter error)
    {
        var validator = SchemaValidatorSelector.Select(SchemaValidators, Environment.GetEnvironmentVariable(SchemaValidatorSelector.EnvironmentVariable), out var problem);
        if (validator is null)
        {
            error.WriteLine("error: " + problem);
            return null;
        }
        return new MappingSerializer(validator);
    }
}
