using System.Text.Json;
using System.Text.Json.Nodes;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;
using ZoatStudio.Core.Mapping;

namespace ZoatStudio.Mapping;

public sealed record MappingLoadResult(MappingDefinition? Definition, IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool Succeeded => Definition is not null && Diagnostics.All(d => d.Severity != Severity.Error);
}

/// <summary>Reads and writes Mapping Definitions. Every file is checked against the JSON Schema before it is read into records.</summary>
public sealed class MappingSerializer(IJsonSchemaValidator schemaValidator)
{
    private static readonly JsonDocumentOptions ParseOptions = new() { AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    public MappingLoadResult Deserialize(string json, string? fileName = null)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(json, documentOptions: ParseOptions);
        }
        catch (JsonException ex)
        {
            return Failed(MappingDiagnosticCodes.NotValidJson, $"Not valid JSON: {ex.Message}", fileName, ex.LineNumber is { } line ? (int)line + 1 : null);
        }

        if (node is not JsonObject root)
        {
            return Failed(MappingDiagnosticCodes.SchemaViolation, "The file must contain a JSON object.", fileName);
        }

        if (root["formatVersion"] is JsonValue version && version.TryGetValue<string>(out var text) && text != MappingDefinition.CurrentFormatVersion)
        {
            return Failed(MappingDiagnosticCodes.UnsupportedFormatVersion,
                $"Format version '{text}' is not supported; this version of Zoat Studio reads '{MappingDefinition.CurrentFormatVersion}'.", fileName);
        }

        var violations = schemaValidator.Validate(root, MappingSchema.Json, MappingDiagnosticCodes.SchemaViolation)
            .Select(d => d with { Location = (d.Location ?? new DiagnosticLocation()) with { File = fileName } })
            .ToList();
        if (violations.Count > 0)
        {
            return new MappingLoadResult(null, violations);
        }

        ApplyDefaults(root);
        try
        {
            var definition = root.Deserialize<MappingDefinition>(MappingJson.Options);
            return definition is null
                ? Failed(MappingDiagnosticCodes.CannotRead, "The file is empty.", fileName)
                : new MappingLoadResult(definition, []);
        }
        catch (JsonException ex)
        {
            return Failed(MappingDiagnosticCodes.CannotRead, $"The file could not be read: {ex.Message}", fileName);
        }
    }

    /// <summary>
    /// Checks an in-memory definition against the mapping JSON Schema, as loading would. Mid-edit states (an empty path, a function
    /// with no name) fail here; saving them would write a file that cannot be opened again.
    /// </summary>
    public IReadOnlyList<Diagnostic> CheckSchema(MappingDefinition definition, string? fileName = null)
    {
        var node = JsonSerializer.SerializeToNode(definition, MappingJson.Options);
        return [.. schemaValidator.Validate(node, MappingSchema.Json, MappingDiagnosticCodes.SchemaViolation)
            .Select(d => d with { Location = (d.Location ?? new DiagnosticLocation()) with { File = fileName } })];
    }

    /// <summary>Writes the definition with 2-space indentation, stable member order and LF line endings.</summary>
    /// <param name="schemaPath">When given, written as the "$schema" member (the record has no member for it, so it is not kept on load).</param>
    public string Serialize(MappingDefinition definition, string? schemaPath = null)
    {
        var node = JsonSerializer.SerializeToNode(definition, MappingJson.Options)!.AsObject();
        if (schemaPath is not null)
        {
            node.Insert(0, "$schema", schemaPath);
        }
        return node.ToJsonString(MappingJson.Options) + "\n";
    }

    private static void ApplyDefaults(JsonObject root)
    {
        root.Remove("$schema");
        root["parameters"] ??= new JsonArray();
        root["lookupTables"] ??= new JsonArray();
        root["overrides"] ??= new JsonArray();
        var unmapped = root["unmapped"] as JsonObject ?? new JsonObject();
        unmapped["source"] ??= new JsonArray();
        unmapped["target"] ??= new JsonArray();
        root["unmapped"] = unmapped;
        root["output"] ??= new JsonObject();
        foreach (var side in new[] { "source", "target" })
        {
            var spec = (JsonObject)root[side]!;
            spec["namespaces"] ??= new JsonObject();
            spec["sampleRefs"] ??= new JsonArray();
        }
    }

    private static MappingLoadResult Failed(string code, string message, string? file, int? line = null) =>
        new(null, [new Diagnostic(Severity.Error, code, message, new DiagnosticLocation(File: file, Line: line))]);
}
