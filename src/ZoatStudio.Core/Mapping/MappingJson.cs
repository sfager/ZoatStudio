using System.Text.Json;
using System.Text.Json.Serialization;

namespace ZoatStudio.Core.Mapping;

/// <summary>The one set of JSON options for Mapping Definitions: camelCase names, camelCase string enums, LF, nulls left out.</summary>
public static class MappingJson
{
    public static JsonSerializerOptions Options { get; } = Create();

    private static JsonSerializerOptions Create()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DictionaryKeyPolicy = null,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            AllowOutOfOrderMetadataProperties = true,
            WriteIndented = true,
            IndentSize = 2,
            NewLine = "\n",
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        options.Converters.Add(new XsltVersionConverter());
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.MakeReadOnly(populateMissingResolver: true);
        return options;
    }
}

/// <summary>Writes <see cref="XsltVersion.V1_0"/> as "1.0" and <see cref="XsltVersion.V2_0"/> as "2.0".</summary>
public sealed class XsltVersionConverter : JsonConverter<XsltVersion>
{
    public override XsltVersion Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.GetString() switch
        {
            "1.0" => XsltVersion.V1_0,
            "2.0" => XsltVersion.V2_0,
            var other => throw new JsonException($"Unknown XSLT version '{other}'. Use \"1.0\" or \"2.0\"."),
        };

    public override void Write(Utf8JsonWriter writer, XsltVersion value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value == XsltVersion.V1_0 ? "1.0" : "2.0");
}
