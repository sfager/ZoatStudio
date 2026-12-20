# 0008: AI provider packages, profiles and the run log

- Status: accepted
- Date: 2026-12-20
- Milestone: M3

## Context

The guide says `MappingAnalyzer` depends only on `Microsoft.Extensions.AI.IChatClient`, that provider profiles live in app
settings, that API keys never reach files, and that provider packages need Stephen's approval before they are added.

## Decision

- Stephen approved these packages on 2026-12-20: `Microsoft.Extensions.AI` 11.1.0, `Microsoft.Extensions.AI.OpenAI` 11.1.0
  (which brings `OpenAI` 2.15.0) and `OllamaSharp` 5.5.6. The Microsoft Ollama package is preview only, so OllamaSharp,
  which implements `IChatClient`, is used.
- `ZoatStudio.AI` references only `Microsoft.Extensions.AI`. The provider packages are referenced only by the new
  `ZoatStudio.AI.Providers` project (`ChatClientFactory`), which the CLI references, and Web will in M4. Architecture tests
  enforce both, and that Core references no `Microsoft.Extensions.*` assembly.
- Settings are read from `settings.json` (path in `ZOATSTUDIO_SETTINGS`, else the user's application data folder) with
  `System.Text.Json` only, so no configuration or DI packages were added. File profiles are merged over built-in defaults:
  `ollama` (local, model name is a placeholder) as the default, and `openai`. Unknown members and unknown default profiles
  are errors, so a typo never silently changes the provider.
- A profile names the environment variable that holds its key (`ZOATSTUDIO_OPENAI_KEY` by default). Keys are never read from
  or written to settings, project files or the AI log.
- Each AI run is written to `.zoatstudio/ai-log/<time>-<prompt version>.json` with every message sent and received and the
  diagnostics. The log holds sample values only when sharing them was on for the run.
- Sample values are shared by default and `ai.shareSampleValues: false` in the manifest removes them from the outlines.
- The reply is always validated locally. By default the request asks for a JSON object only (`responseFormat: "json"`).
  Sending the proposal JSON Schema (`"schema"`) is opt-in per profile: the schema is recursive, and in the first live run a
  local Ollama model given it returned only the root rule with no children, while the same prompt without it nested correctly.

## Consequences

- Dropping or replacing a provider touches one project.
- Azure OpenAI and Anthropic (M6) are new cases in `ChatClientFactory` plus packages to approve then.
- A model name in the defaults is a guess; the user is expected to set theirs in settings.json.
