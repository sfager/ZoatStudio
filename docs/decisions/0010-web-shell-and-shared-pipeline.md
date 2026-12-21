# 0010: Web shell, shared pipeline project and open-by-path

- Status: accepted
- Date: 2026-12-20
- Milestone: M4 (PR A)

## Context

M4 puts a project workspace in the Web app. Four choices came up.

1. The generate and test steps lived in the CLI (`ProjectPipeline`). ADR 0006 said Web would reuse them.
2. A browser cannot give the server a folder path, and `InputFile` gives only file contents.
3. `settings.json` was read by `AiAppSettings` alone, with unknown members rejected. A second section (recent projects) would
   have made AI settings fail to load and silently fall back to the Ollama defaults.
4. bUnit 2.15.2 and MudBlazor 9.16.0 bring `Microsoft.Extensions.Validation` 10.0.13 into the test graph. It has a
   high-severity advisory (GHSA-rqwp-67g9-2w53, fixed in 10.0.16), and warnings are errors.

## Decision

1. **New project `ZoatStudio.Pipeline`** (Core, Schema, Mapping, Generator, Engines, Projects). It holds `ProjectPipeline`
   (analyse documents, generate, write, compile, run tests). `ZoatStudio.Projects` may only reference Core and Mapping, so it
   could not live there. The pipeline takes no JSON Schema validator: each host builds its `ProjectStore` with its own list, so
   the `UseJsonSchemaNet` opt-out stays a host choice. Web has the same property and conditional reference as the CLI. Both builds
   with `-p:UseJsonSchemaNet=false` were checked for the absence of JsonSchema.Net, Json.More, JsonPointer.Net and Humanizer.
2. **Open a project by a typed path.** The server reads the path, so anyone who can reach the server can read what it can read.
   The Web app stays bound to `localhost` (`Urls` and `AllowedHosts` in `appsettings.json`). A hosted deployment needs a different
   design (an upload or a workspace root) and is out of scope. Uploaded file names are reduced to a plain file name, must match
   `.xsd` or `.xml` for their kind, and are resolved through `ProjectPaths.TryResolve`.
3. **`settings.json` has sections, each owned by one reader.** `UserSettingsFile` (Core) reads the whole object and replaces one
   section, leaving the others as they are (atomic write). `AiAppSettings` reads only `ai`; `RecentProjects` owns
   `recentProjects`. Unknown top-level sections are ignored by both. A damaged file makes the recent list empty and is never
   overwritten.
4. **Pin `Microsoft.Extensions.Validation` 10.0.16** centrally (transitive pinning on), approved by Stephen on 2026-12-20. Remove it
   when bUnit and MudBlazor depend on 10.0.16 or later.
5. **State service.** `WorkspaceState` is scoped per circuit. It holds the project, the dirty flag, diagnostics, test output, the
   selected mapping, rule and file, and the running operation with its `CancellationTokenSource`. It raises `Changed`; components
   subscribe and unsubscribe in `Dispose`. It calls services and holds no mapping logic.
6. **New project and add file belong to `ProjectStore`; new mapping to `ProjectEditor`.** A new mapping starts with its root
   container rule (context `/<source root>`), so it opens without ZS2016. Generate and Run tests are in the M4a command bar;
   Analyze with AI waits for M4b, where its suggestions are reviewed.

## Consequences

- The CLI and Web share one pipeline. CLI commands behave as before (the integration tests pass unchanged).
- A new section in `settings.json` no longer breaks AI settings. Tests cover a file with `recentProjects`, a custom AI profile and an
  unknown section.
- Packages: MudBlazor 9.16.0 in Web, bUnit 2.15.2 in Web.Tests only, one security pin.
- Not verified in a real browser: the app was started and its pages and MudBlazor assets fetched (HTTP 200), but the browser tool could
  not reach the local server. Component behaviour is covered by bUnit only.
