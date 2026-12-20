using System.Text.Json;
using System.Text.Json.Nodes;
using ZoatStudio.Core.Abstractions;
using ZoatStudio.Core.Diagnostics;

namespace ZoatStudio.Mapping;

/// <summary>
/// A small JSON Schema validator with no package dependencies. It supports the keywords the Mapping Definition schema uses and
/// refuses (<see cref="NotSupportedException"/>) any other keyword, so a schema is never silently under-checked.
/// Supported: $ref (to "#/..." pointers), $defs, type, required, properties, additionalProperties, items, enum, const,
/// minimum, maximum, minLength, minItems, oneOf. Annotation keywords ($schema, $id, title, description, default, examples)
/// are ignored.
/// </summary>
public sealed class HandWrittenJsonSchemaValidator : IJsonSchemaValidator
{
    private static readonly HashSet<string> Supported = new(StringComparer.Ordinal)
    {
        "$ref", "$defs", "type", "required", "properties", "additionalProperties", "items", "enum", "const",
        "minimum", "maximum", "minLength", "minItems", "oneOf",
    };

    private static readonly HashSet<string> Annotations = new(StringComparer.Ordinal)
    {
        "$schema", "$id", "title", "description", "default", "examples", "$comment",
    };

    public string Name => "handwritten";

    public IReadOnlyList<Diagnostic> Validate(JsonNode? instance, string schema, string code)
    {
        var root = JsonNode.Parse(schema) ?? throw new ArgumentException("The schema is empty.", nameof(schema));
        CheckKeywords(root, "#");
        var errors = new List<Diagnostic>();
        Check(root, root, instance, "", errors, code);
        return errors;
    }

    private static void CheckKeywords(JsonNode? node, string where)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (var (key, value) in obj)
                {
                    var isKeyword = Supported.Contains(key) || Annotations.Contains(key);
                    // Keys under properties and $defs are names, not keywords.
                    if (where.EndsWith("/properties", StringComparison.Ordinal) || where.EndsWith("/$defs", StringComparison.Ordinal))
                    {
                        CheckKeywords(value, where + "/" + key);
                        continue;
                    }
                    if (key is "const" or "enum" or "default" or "examples" or "required" or "type")
                    {
                        if (!isKeyword)
                        {
                            throw new NotSupportedException($"Unsupported JSON Schema keyword '{key}' at {where}.");
                        }
                        continue;
                    }
                    if (!isKeyword)
                    {
                        throw new NotSupportedException($"Unsupported JSON Schema keyword '{key}' at {where}.");
                    }
                    CheckKeywords(value, where + "/" + key);
                }
                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    CheckKeywords(array[i], where + "/" + i);
                }
                break;
        }
    }

    private static bool Matches(JsonNode root, JsonNode schema, JsonNode? instance)
    {
        var errors = new List<Diagnostic>();
        Check(root, schema, instance, "", errors, "");
        return errors.Count == 0;
    }

    private static void Check(JsonNode root, JsonNode schema, JsonNode? instance, string pointer, List<Diagnostic> errors, string code)
    {
        if (schema is JsonValue { } booleanSchema && booleanSchema.TryGetValue<bool>(out var allowed))
        {
            if (!allowed)
            {
                Fail(errors, code, pointer, "no value is allowed here");
            }
            return;
        }
        if (schema is not JsonObject obj)
        {
            throw new NotSupportedException($"A schema must be an object or a boolean; found {schema.GetValueKind()}.");
        }

        if (obj["$ref"]?.GetValue<string>() is { } reference)
        {
            Check(root, Resolve(root, reference), instance, pointer, errors, code);
        }

        if (obj["type"] is { } typeNode && !TypeMatches(typeNode, instance))
        {
            Fail(errors, code, pointer, $"expected {Describe(typeNode)} but found {Kind(instance)}");
            return;
        }
        if (obj["const"] is { } constant && !JsonNode.DeepEquals(constant, instance))
        {
            Fail(errors, code, pointer, $"must be {constant.ToJsonString()}");
        }
        if (obj["enum"] is JsonArray options && !options.Any(o => JsonNode.DeepEquals(o, instance)))
        {
            Fail(errors, code, pointer, $"must be one of {string.Join(", ", options.Select(o => o?.ToJsonString()))}");
        }

        if (instance is JsonValue value)
        {
            CheckValue(obj, value, pointer, errors, code);
        }
        if (instance is JsonObject target)
        {
            CheckObject(root, obj, target, pointer, errors, code);
        }
        if (instance is JsonArray array)
        {
            CheckArray(root, obj, array, pointer, errors, code);
        }
        if (obj["oneOf"] is JsonArray branches)
        {
            CheckOneOf(root, branches, instance, pointer, errors, code);
        }
    }

    private static void CheckValue(JsonObject schema, JsonValue value, string pointer, List<Diagnostic> errors, string code)
    {
        if (value.GetValueKind() == JsonValueKind.Number)
        {
            var number = value.GetValue<double>();
            if (schema["minimum"] is { } minimum && number < minimum.GetValue<double>())
            {
                Fail(errors, code, pointer, $"must be at least {minimum.ToJsonString()}");
            }
            if (schema["maximum"] is { } maximum && number > maximum.GetValue<double>())
            {
                Fail(errors, code, pointer, $"must be at most {maximum.ToJsonString()}");
            }
        }
        if (value.GetValueKind() == JsonValueKind.String && schema["minLength"] is { } minLength)
        {
            if (value.GetValue<string>().EnumerateRunes().Count() < minLength.GetValue<int>())
            {
                Fail(errors, code, pointer, $"must have at least {minLength.GetValue<int>()} character(s)");
            }
        }
    }

    private static void CheckObject(JsonNode root, JsonObject schema, JsonObject instance, string pointer, List<Diagnostic> errors, string code)
    {
        if (schema["required"] is JsonArray required)
        {
            foreach (var name in required.Select(r => r!.GetValue<string>()).Where(name => !instance.ContainsKey(name)))
            {
                Fail(errors, code, pointer, $"is missing required member '{name}'");
            }
        }

        var properties = schema["properties"] as JsonObject;
        var additional = schema["additionalProperties"];
        foreach (var (name, member) in instance)
        {
            var memberPointer = pointer + "/" + Escape(name);
            if (properties?[name] is { } propertySchema)
            {
                Check(root, propertySchema, member, memberPointer, errors, code);
            }
            else if (additional is not null)
            {
                Check(root, additional, member, memberPointer, errors, code);
            }
        }
    }

    private static void CheckArray(JsonNode root, JsonObject schema, JsonArray instance, string pointer, List<Diagnostic> errors, string code)
    {
        if (schema["minItems"] is { } minItems && instance.Count < minItems.GetValue<int>())
        {
            Fail(errors, code, pointer, $"must have at least {minItems.GetValue<int>()} item(s)");
        }
        if (schema["items"] is { } items)
        {
            for (var i = 0; i < instance.Count; i++)
            {
                Check(root, items, instance[i], pointer + "/" + i, errors, code);
            }
        }
    }

    private static void CheckOneOf(JsonNode root, JsonArray branches, JsonNode? instance, string pointer, List<Diagnostic> errors, string code)
    {
        var matching = branches.Count(branch => Matches(root, branch!, instance));
        if (matching == 1)
        {
            return;
        }
        if (matching == 0 && instance is JsonObject obj && obj["kind"] is { } kind)
        {
            // Point at the branch the "kind" asks for, so the message names the real problem.
            var byKind = branches.Where(b => Resolved(root, b!) is JsonObject r
                && r["properties"]?["kind"]?["const"] is { } c && JsonNode.DeepEquals(c, kind)).ToList();
            if (byKind.Count == 1)
            {
                Check(root, byKind[0]!, instance, pointer, errors, code);
                return;
            }
            Fail(errors, code, pointer + "/kind", $"unknown kind {kind.ToJsonString()}");
            return;
        }
        Fail(errors, code, pointer, matching == 0 ? "does not match any allowed form" : "matches more than one allowed form");
    }

    private static JsonNode Resolved(JsonNode root, JsonNode schema) =>
        schema is JsonObject obj && obj["$ref"]?.GetValue<string>() is { } reference ? Resolve(root, reference) : schema;

    private static JsonNode Resolve(JsonNode root, string reference)
    {
        if (!reference.StartsWith("#", StringComparison.Ordinal))
        {
            throw new NotSupportedException($"Only local references are supported; found '{reference}'.");
        }
        var current = root;
        foreach (var part in reference.TrimStart('#').Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var key = part.Replace("~1", "/").Replace("~0", "~");
            current = (current as JsonObject)?[key] ?? throw new NotSupportedException($"Reference '{reference}' does not resolve.");
        }
        return current;
    }

    private static bool TypeMatches(JsonNode typeNode, JsonNode? instance) =>
        typeNode switch
        {
            JsonArray types => types.Any(t => TypeMatches(t!, instance)),
            _ => typeNode.GetValue<string>() switch
            {
                "object" => instance is JsonObject,
                "array" => instance is JsonArray,
                "string" => instance?.GetValueKind() == JsonValueKind.String,
                "number" => instance?.GetValueKind() == JsonValueKind.Number,
                "integer" => instance?.GetValueKind() == JsonValueKind.Number && IsWhole(instance),
                "boolean" => instance?.GetValueKind() is JsonValueKind.True or JsonValueKind.False,
                "null" => instance is null || instance.GetValueKind() == JsonValueKind.Null,
                var other => throw new NotSupportedException($"Unsupported type '{other}'."),
            },
        };

    private static bool IsWhole(JsonNode node)
    {
        var number = node.GetValue<double>();
        return number == Math.Floor(number);
    }

    private static string Describe(JsonNode typeNode) =>
        typeNode is JsonArray types ? string.Join(" or ", types.Select(t => t!.GetValue<string>())) : typeNode.GetValue<string>();

    private static string Kind(JsonNode? node) =>
        node is null ? "null" : node.GetValueKind() switch
        {
            JsonValueKind.True or JsonValueKind.False => "boolean",
            var kind => kind.ToString().ToLowerInvariant(),
        };

    private static string Escape(string name) => name.Replace("~", "~0").Replace("/", "~1");

    private static void Fail(List<Diagnostic> errors, string code, string pointer, string message) =>
        errors.Add(new Diagnostic(Severity.Error, code, (pointer.Length == 0 ? "(root)" : pointer) + " " + message,
            new DiagnosticLocation(Path: pointer.Length == 0 ? "/" : pointer)));
}
