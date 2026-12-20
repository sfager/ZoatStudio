using System.Text.Json.Nodes;
using ZoatStudio.Core.Diagnostics;

namespace ZoatStudio.Core.Abstractions;

/// <summary>
/// Checks a JSON document against a JSON Schema. Implementations are interchangeable, so people who do not want a given
/// package can supply their own. Each violation is one error <see cref="Diagnostic"/> whose location path is a JSON Pointer.
/// </summary>
public interface IJsonSchemaValidator
{
    /// <summary>Short name used in settings and logs, for example "handwritten" or "jsonschemanet".</summary>
    string Name { get; }

    /// <param name="instance">The parsed document.</param>
    /// <param name="schema">The JSON Schema text.</param>
    /// <param name="code">Diagnostic code to give each violation.</param>
    IReadOnlyList<Diagnostic> Validate(JsonNode? instance, string schema, string code);
}
