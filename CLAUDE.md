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
dotnet run --project src/ZoatStudio.Cli -- <command>
```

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

- **Milestone:** M1 (schema analysis) committed (`f5a7c00`) and pushed on branch `m1-schema-analysis` (off
  `m0-scaffolding`) on 2026-12-19. Release build (0 warnings) and `dotnet test` pass locally with exit code 0.
- **M1 contents:** Core `Diagnostic` and `SchemaModel` types; `ZoatStudio.Schema` (`XsdSchemaReader`, `SampleSchemaInferrer`,
  `SchemaModelMerger`, `SchemaOutlineWriter`, `SchemaAnalyzer`); CLI `zoatstudio analyze`; Web `/documents` page;
  fixtures and golden outlines; ADRs 0003 and 0004; codes ZS1001-ZS1010.
- **Not verified:** CI has never run (M0 or M1): `ci.yml` triggers on pull requests and pushes to `main`, and no PR is open
  yet. The Documents page upload flow was checked only by rendering the page (no browser; bUnit arrives in M4).
  `MaxCharactersInDocument` is not yet bound to app settings.
- **Next:** open the PR so CI runs on all three platforms, review M1, then start M2.
