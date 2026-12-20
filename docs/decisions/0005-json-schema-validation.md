# 0005: JSON Schema validation is an abstraction with two implementations

- Status: accepted
- Date: 2026-12-20
- Milestone: M2

## Context

Mapping Definitions are validated against `schemas/mapping-definition.schema.json` (Draft 2020-12) before anything else
reads them. The .NET libraries that do this well include JsonSchema.Net. Its source is MIT, but the NuGet binary from
version 9 ships under the Open Source Maintenance Fee agreement, which asks a fee of revenue-generating users with annual
gross revenue of US$10,000 or more. Zoat Studio is open source and earns nothing, but people who bundle its binaries
into a commercial product may owe the fee.

## Decision

- `ZoatStudio.Core` declares `IJsonSchemaValidator` (`Name`, `Validate(instance, schema, code)`).
- `ZoatStudio.Mapping` holds `HandWrittenJsonSchemaValidator`. It has no packages. It supports exactly the keywords the
  schema uses (`$ref`, `$defs`, `type`, `required`, `properties`, `additionalProperties`, `items`, `enum`, `const`,
  `minimum`, `maximum`, `minLength`, `minItems`, `oneOf`) and throws `NotSupportedException` for any other keyword, so a
  schema edit cannot be silently ignored.
- `ZoatStudio.Mapping.JsonSchemaNet` holds `JsonSchemaNetValidator`, the only project that references JsonSchema.Net.
- `JsonSchemaValidatorConformanceTests` runs one set of documents through both and requires the same verdicts and the
  same JSON Pointers.
- The CLI and Web pick one by name through `SchemaValidatorSelector`. `ZOATSTUDIO_SCHEMA_VALIDATOR` is `jsonschemanet`
  (the default during development) or `handwritten`. Building with `-p:UseJsonSchemaNet=false` leaves the package out
  of the output, and the selector then falls back to the hand-written validator.

## Consequences

- Anyone who wants no fee exposure builds with the opt-out and ships no JsonSchema.Net binary.
- Two implementations must stay in step; the conformance tests are what holds them together.
- Changing the Mapping Definition schema to use a new keyword means extending the hand-written validator first.
