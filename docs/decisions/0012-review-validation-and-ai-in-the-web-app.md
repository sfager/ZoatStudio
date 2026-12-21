# 0012: Review, filters, background validation and Analyze with AI in the Web app

- Status: accepted
- Date: 2026-12-21
- Milestone: M4 (PR B2)

## Decision

1. **Approve and reject** are pure functions in `RuleReview` (`ZoatStudio.Mapping`). Only `status` changes; origin, confidence and rationale
   stay, so an approved AI rule still shows where it came from. A rejected rule stays in the file (the analyzer does not propose it again,
   ADR 0009) and is never generated. "Approve all" approves suggested rules with confidence **at least** 0.9 (the guide says "above";
   a rule at exactly 0.9 is meant to count). A rule without a confidence never qualifies.
2. **Filters** (`RuleTreeFilter`): All, Unmapped targets, Suggested, With diagnostics. A match is shown with the nodes above it; those
   ancestors are not counted as matches. One filter at a time, so the meaning of each count is plain.
3. **Background validation**: each change to the open mapping restarts a 300 ms timer. When edits pause, `MappingValidator` runs off the
   dispatcher and the result goes to the diagnostics panel, only if it is still for the current definition. Validation results and the
   last action's diagnostics are kept apart in `WorkspaceState`, so validating does not wipe a message such as ZS2053. A repeated
   identical result does not notify. Validation runs while the Mapping page (or the command bar, which injects the workspace) is alive.
4. **Analyze with AI** (`MappingWorkspace.AnalyzeWithAiAsync`) uses the same `MappingAnalyzer`, `MappingMerger` and `FolderAiRunLog` as
   the CLI. The result is an ordinary unsaved edit (Save writes it). It runs through the existing busy state, so progress and Cancel
   come for free. If the mapping is edited while the model works, the result is **discarded** (ZS2060) rather than overwrite the edit.
   The chat client comes from `IAiClientSource`, so tests use the fake client and never a model.
5. **Privacy**: the panel shows which provider and model will be asked. "Share sample values" starts from the project's setting and
   can be changed for the run. For anything but Ollama on this computer it also says that schema structure (and sample values, if
   shared) leave the computer. API keys still come only from environment variables.
6. `ZoatStudio.Web` now references `ZoatStudio.AI.Providers` (allowed: hosts may reference any project). The schema validator became a
   registered service so the analyzer and the project store use the same one.

## Consequences

- The model call is one request; the progress shown is the busy label, not a percentage. Schemas over 400 nodes are still analysed in one
  request (ZS5020), not split per subtree (ADR 0009): that is the next piece of M4.
- Not verified in a real browser, and not run against a live model from the Web app (the CLI run in ADR 0009 used the same analyzer).
- Test helpers wait for markup to settle and act on the renderer's thread: components refresh through queued renders, which made
  find-then-click flaky on Linux and macOS CI before.
