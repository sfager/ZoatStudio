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
dotnet run --project src/ZoatStudio.Cli -- <command>   # analyze [--map <project> <mapping>] | generate <project> | test <project>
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
| `ZoatStudio.AI` | Core, Schema, Mapping, `Microsoft.Extensions.AI` (no provider packages) |
| `ZoatStudio.AI.Providers` | Core, AI, `Microsoft.Extensions.AI.OpenAI`, `OllamaSharp` (ADR 0008) |
| `ZoatStudio.Projects` | Core, Mapping |
| `ZoatStudio.Pipeline` | Core, Schema, Mapping, Generator, Engines, Projects (no JSON Schema validator; hosts pass their own, ADR 0010) |
| `ZoatStudio.Cli`, `ZoatStudio.Web` | any of the above (MudBlazor only in Web; bUnit only in Web.Tests) |

Tests live in `tests/ZoatStudio.*.Tests`; shared scenarios in `tests/Fixtures/`.

## Settled decisions

See `docs/decisions/0001-name-licence-repository.md` and `0002-settled-decisions.md`. In short: default AI provider is
Ollama, sample values shared by default; JSON files only (no SQLite); XSLT 2.0 becomes the default output once the
XmlZoat adapter lands (1.0 until then); XmlZoat comes from a local NuGet package source; desktop shell is .NET MAUI
Blazor Hybrid after M6; no Saxon, XSLT 3.0 is planned in XmlZoat.

## Current state

- **Milestones:** M0, M1, M2 and M3 are merged into `develop` (PRs #3, #4 and #6). Release build 0 warnings and `dotnet test`
  exit 0.
- **Live-model run (done 2026-12-20):** `analyze --map` against local Ollama with `qwen3.5:4b` on the Customer to Person
  fixture produced a definition that validates, generates and runs (ADR 0009 has the details). Without a hint the 4B model
  left out a container `context`, and two rules were dropped by the checks (ZS5010); with a hint all five were accepted.
  Not tried against OpenAI or a larger model.
- **M3 contents:** `IXmlMappingAnalyzer` / `ITargetSchemaDrafter` (Core); `MappingAnalyzer` (prompt, one repair, ZS5010-5013
  drops, `MappingMerger`), `TargetSchemaDrafter`, `AiAppSettings` profiles and `FolderAiRunLog` (`ZoatStudio.AI`);
  `ChatClientFactory` for Ollama and OpenAI (`ZoatStudio.AI.Providers`); `ai-mapping-proposal.schema.json`; prompts
  `mapping-analysis.v1` and `target-draft.v1`; CLI `analyze --map <project> <mapping> [--hint ...] [--profile ...]`.
  ADRs 0008 and 0009; codes ZS5001-ZS5020. Recorded replies are in `tests/Fixtures/ai/`.
- **Packages added (approved 2026-12-20):** `Microsoft.Extensions.AI` 11.1.0, `Microsoft.Extensions.AI.OpenAI` 11.1.0,
  `OllamaSharp` 5.5.6.
- **Not verified:** the OpenAI client (only constructed in tests, never called). The Web project does
  not use the AI pipeline yet (it does since M4 PR B2). `ZoatStudio.Generator.Tests` still has no tests of its own.
- **M4 PR A (shell, on branch `m4a-web-shell-projects`, not merged):** MudBlazor layout with command bar (Open, New, Save, Generate,
  Run tests, Cancel), project explorer, diagnostics panel (sort by severity, click selects the rule or file), Project page
  (open by typed path, recent projects, new project, upload schemas and samples, new mapping with its root rule),
  `WorkspaceState`, shared `ZoatStudio.Pipeline`, `settings.json` sections. ADR 0010; codes ZS2046-ZS2052. Packages approved
  2026-12-20: MudBlazor 9.16.0, bUnit 2.15.2, and a pin of `Microsoft.Extensions.Validation` 10.0.16 (advisory).
  **M4a done when:** these flows pass in bUnit (open, new, upload, new mapping, save and reopen byte-identical, explorer, diagnostics
  sort and click, Documents upload) and `dotnet build` and `dotnet test` are clean. **Not verified in a real browser** (see ADR 0010).
- **M4 PR B1 (merged, PR #9):** `MappingEditor`, `RuleContexts`, `ValueExprs`, `RuleTreeBuilder`; Mapping page with source and rule trees
  (drag and drop plus click-to-map), an inspector for every value kind, parameters and lookup tables, a documents panel; the Save gate
  (ZS2053); New mapping picks schema and samples (ZS2058, ZS2059). ADR 0011.
- **M4 PR B2 (review, validation, AI; branch `m4b2-approval-validation-ai`, not merged):** `RuleReview` (approve, reject, reopen, "Approve all"
  at 0.9 or above), `RuleTreeFilter` (unmapped, suggested, with diagnostics), background validation debounced 300 ms into the diagnostics
  panel, and "Analyze with AI" (command bar and a panel: provider shown, share-samples checkbox, hints, questions, Cancel; result is an
  unsaved edit, discarded with ZS2060 if the mapping changed meanwhile; ZS5021 when no client). ADR 0012; codes ZS2060, ZS5021.
  **Done when:** bUnit covers the approve/reject flow, the filters, validation and the AI run with the fake client (all pass, stable under load).
  **Not verified in a real browser**, and the Web AI path has not been run against a live model.
- **M4 PR B2 is merged (PR #10).**
- **M4 PR C (per-part analysis, branch `m4c-per-subtree-analysis`, not merged):** a target of more than 400 nodes is cut into parts (`MappingAnalyzer.Partition`), one request per part
  with the whole source, rules joined and checked per part. ZS5022 (Info); ZS5020 is now for the source only. ADR 0013. **Done when:** fake-client tests cover
  the split, the join, a failed part and the log. 
- **Live split run (2026-12-22):** `qwen3.5:9b` on a synthetic 453-node target: 2 requests, 8.5 min, rules joined (ADR 0013). A timeout is now ZS5002, not a silent cancel (branch `m4d-timeout-is-a-failure`).
- **Per-part progress (branch `m4e-per-part-progress`, not merged):** `MappingAnalysisOptions.Progress`; the command bar shows the part number and the CLI prints a line per part.
- **Packages added (approved 2026-12-23):** `BlazorMonaco` 3.5.0 (bundles Monaco, nothing from a CDN; no known vulnerabilities).
- **M5 PR A (XSLT workspace; branch `m5a-xslt-workspace`, not merged):** `/xslt` tab with the generated stylesheet in Monaco (markers, overridden
  templates tinted, click a line to select its rule), a template list, override create/edit/apply/remove, "Include suggested rules" preview, and
  eject to XSLT (manifest `ejected`, `ejected/<id>.xslt`; Generate leaves it alone, Run tests runs it). `RuleOverrides` (Mapping), `XsltWorkspace`,
  `CodeEditor` (Web), `GenerationResult.RuleAtLine`. Generator fixes: templates below an overridden rule are still written, `zs-replace` helper
  for overrides, whitespace in `xsl:text`, override line range without trace comments. ADR 0014; codes ZS2061-ZS2063.
  **Done when:** an override survives an AI re-run and a regeneration, an engine error in an override names the rule, and every fixture scenario
  gives the same output with all templates overridden by their own text (all in `dotnet test`). **Not verified in a real browser** (Monaco).
- **M5 PR A is merged (PR #14).**
- **M5 PR B (Test workspace; branch `m5b-test-workspace`, not merged):** `/tests` tab: case list (run one, run all, status, preview and stale labels), output in Monaco,
  side-by-side diff with the expected file (`DiffEditor`), schema-error markers, `xsl:message` output, "Include suggested rules" preview, ejected mappings run their file.
  `TestRuns` (structured results), `TestWorkspace`, `WorkspaceState.RunTestCasesAsync`, an optional case filter on `ProjectPipeline.TestMappingAsync`. ADR 0015.
  **Done when:** every fixture scenario runs and passes as a project through the UI's run call, and the bUnit click-through on the sample project passes (in `dotnet test`).
  **Not verified in a real browser** (Monaco diff). Creating test cases in the UI is not built.
- **Next:** M5 review, then M6 (XmlZoat adapter).
