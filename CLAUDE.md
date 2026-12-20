# Zoat Studio

Zoat Studio is an XML transformation IDE in C# on .NET 10. Users map a source XML structure to a target structure;
the mapping is saved as a JSON **Mapping Definition**, and a deterministic generator compiles it to XSLT.
AI proposes mappings; it never writes XSLT.

The full specification is `docs/IMPLEMENTATION_GUIDE.md`. Read it once before starting a milestone, then re-read the
section for the component you are building. Decisions are recorded in `docs/decisions/`.

## Non-negotiable rules

- **The Mapping Definition is the source of truth.** The AI produces Mapping Definitions, never XSLT. The XSLT
  generator is the only component that writes XSLT, except for user overrides.
- **The generator is deterministic.** The same definition and options always produce byte-identical XSLT.
- **Dependencies point inward.** `ZoatStudio.Core` references nothing else in the solution and no UI, AI or engine
  packages. `CoreDependencyTests` enforces this.
- **No live AI calls in tests.** Use a fake chat client with recorded responses.
- **Secure XML reading everywhere.** Set `DtdProcessing.Prohibit` and `XmlResolver = null` on every `XmlReader`, and
  keep `document()` and script disabled in `XslCompiledTransform`.
- **No new NuGet packages** beyond those named in the guide without asking Stephen first.
- **Ask before changing the Mapping Definition format.** It is a published contract with a JSON Schema and a version number.

## Working rules

- Build one milestone at a time (guide: Milestones). A milestone is done only when its acceptance criteria pass in
  `dotnet test`.
- At the end of each milestone: run `dotnet build` and `dotnet test`, update "Current state" below, and stop for review.
- Record each significant design choice as a short ADR in `docs/decisions/NNNN-title.md` (template: `0000-template.md`).
- Add every new diagnostic code to `docs/diagnostics.md`.

## Commands

```sh
dotnet restore ZoatStudio.slnx
dotnet build ZoatStudio.slnx            # warnings are errors
dotnet test ZoatStudio.slnx
dotnet run --project src/ZoatStudio.Web # http://localhost:5000
dotnet run --project src/ZoatStudio.Cli -- <command>   # analyze | generate <project> | test <project>
```

Set `ZOATSTUDIO_SCHEMA_VALIDATOR` to `jsonschemanet` (default) or `handwritten`. Build the CLI with
`-p:UseJsonSchemaNet=false` to leave JsonSchema.Net out of the output (ADR 0005).

Set `ZOATSTUDIO_UPDATE_GOLDEN=1` to accept golden-file changes on purpose.

## Code conventions

- .NET 10, C# latest, nullable enabled, warnings as errors, file-scoped namespaces (`Directory.Build.props`).
- Central package management: versions only in `Directory.Packages.props`; `PackageReference` items carry no version.
- Immutable `record` types for models. Async methods take a `CancellationToken` as their last parameter.
- Errors that users can fix are returned as `Diagnostic` values, not thrown.
- Tests: NUnit, Arrange / Act / Assert with `// Arrange`, `// Act`, `// Assert` comments, test classes named
  `[ClassName]Tests`, test methods named `Test[Method]_When[Condition]_[Expectation]`.
- Names: product "Zoat Studio"; code `ZoatStudio.*`; CLI `zoatstudio`; diagnostics `ZS1xxx`–`ZS5xxx`;
  env vars `ZOATSTUDIO_*`; project manifest `*.zoatstudio.json`; local folder `.zoatstudio/`.

## Project map

| Project | May reference |
| --- | --- |
| `ZoatStudio.Core` | nothing in the solution, no packages |
| `ZoatStudio.Schema`, `.Mapping`, `.Generator` | Core |
| `ZoatStudio.Mapping.JsonSchemaNet` | Core, `JsonSchema.Net` (the only project that references it; see ADR 0005) |
| `ZoatStudio.Engines`, `.Engines.XmlZoat` | Core (+ the XmlZoat package from M6) |
| `ZoatStudio.AI` | Core, Schema, Mapping, `Microsoft.Extensions.AI` |
| `ZoatStudio.Projects` | Core, Mapping |
| `ZoatStudio.Cli`, `ZoatStudio.Web` | any of the above |

Tests live in `tests/ZoatStudio.*.Tests`; shared scenarios in `tests/Fixtures/`.

## Settled decisions

See `docs/decisions/0001-name-licence-repository.md` and `0002-settled-decisions.md`. In short: default AI provider is
Ollama, sample values shared by default; JSON files only (no SQLite); XSLT 2.0 becomes the default output once the
XmlZoat adapter lands (1.0 until then); XmlZoat comes from a local NuGet package source; desktop shell is .NET MAUI
Blazor Hybrid after M6; no Saxon, XSLT 3.0 is planned in XmlZoat.

## Current state

- **Milestones:** M0 and M1 are merged into `develop` (PR #3). M2 is built on branch `m2-mapping-generator` and is **not
  committed yet**; it is waiting for review. Full `dotnet build -c Release` has 0 warnings and `dotnet test` passes.
- **M2 contents:** Mapping Definition records, JSON Schema and `MappingSerializer`; `IJsonSchemaValidator` with a hand-written
  and a JsonSchema.Net implementation (ADR 0005); `MappingValidator` (ZS2xxx); `XsltGenerator` with the 1.0 emitter,
  rule-to-line map and overrides; `XslCompiledTransformEngine`, `EngineRegistry`, `TestRunner`, `XmlDiff`,
  `OutputSchemaValidator`; `ProjectStore`; CLI `generate` and `test`. ADRs 0005-0007; codes ZS2001-ZS2045, ZS3xxx, ZS4xxx.
- **Fixtures:** 11 scenarios under `tests/Fixtures/scenarios/` (each has `mapping.json`, golden `expected.v1.xslt` and
  `expected-output.xml`) and the sample project `tests/Fixtures/projects/customer-integration/`.
- **Deviations from the guide (ADR 0006, proposed):** `status` and `origin` are optional on rules; a repeat rule may carry a
  `value` (format extension, needs approval); a 2.0 definition returns ZS3002 with no XSLT until the XmlZoat adapter (M6)
  instead of an XSLT file plus ZS4001.
- **Not verified:** CI has not run for M2 (only macOS locally). `ZoatStudio.Generator.Tests` has no tests of its own; the
  generator is covered through the scenario tests in `ZoatStudio.Integration.Tests`. The Web project does not use the
  mapping pipeline yet. Branch is based on `develop`; PRs target `develop`.
- **Next:** review M2, commit, open a PR into `develop`, then M3.
