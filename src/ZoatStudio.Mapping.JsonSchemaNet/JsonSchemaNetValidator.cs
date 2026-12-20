using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;

namespace ZoatStudio.Mapping.JsonSchemaNet;

/// <summary>
/// Validates with the JsonSchema.Net package. The package's binary release carries the Open Source Maintenance Fee agreement;
/// builds that want to avoid it leave this project out and use <c>HandWrittenJsonSchemaValidator</c> instead.
/// </summary>
public sealed class JsonSchemaNetValidator : IJsonSchemaValidator
{
    // JsonSchema.Net registers each schema $id in a registry and refuses to register one twice. Each distinct schema text is
    // therefore compiled once, into a registry of its own, and reused.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, Lazy<JsonSchema>> Compiled = new(StringComparer.Ordinal);

    public string Name => "jsonschemanet";

    public IReadOnlyList<Diagnostic> Validate(JsonNode? instance, string schema, string code)
    {
        var compiled = Compiled.GetOrAdd(schema, text => new Lazy<JsonSchema>(
            () => JsonSchema.FromText(text, new BuildOptions { SchemaRegistry = new SchemaRegistry() }))).Value;
        var element = instance is null ? JsonDocument.Parse("null").RootElement : JsonSerializer.SerializeToElement(instance);
        var result = compiled.Evaluate(element, new EvaluationOptions { OutputFormat = OutputFormat.List });
        if (result.IsValid)
        {
            return [];
        }

        var errors = new List<Diagnostic>();
        foreach (var detail in Flatten(result).Where(d => d.Errors is { Count: > 0 }))
        {
            var pointer = detail.InstanceLocation.ToString();
            pointer = pointer.StartsWith('#') ? pointer.TrimStart('#') : pointer;
            foreach (var (keyword, message) in detail.Errors!)
            {
                errors.Add(new Diagnostic(Severity.Error, code, $"{(pointer.Length == 0 ? "(root)" : pointer)} {message} ({keyword})",
                    new DiagnosticLocation(Path: pointer.Length == 0 ? "/" : pointer)));
            }
        }
        if (errors.Count == 0)
        {
            errors.Add(new Diagnostic(Severity.Error, code, "(root) does not match the schema.", new DiagnosticLocation(Path: "/")));
        }
        return errors;
    }

    private static IEnumerable<EvaluationResults> Flatten(EvaluationResults result)
    {
        yield return result;
        foreach (var detail in result.Details ?? [])
        {
            foreach (var inner in Flatten(detail))
            {
                yield return inner;
            }
        }
    }
}
