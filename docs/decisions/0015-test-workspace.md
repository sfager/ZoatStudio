# 0015: Test workspace

- Status: accepted
- Date: 2026-12-23
- Milestone: M5 (PR B)

## Context

M5 PR B adds the Test tab: run a mapping's test cases from the UI, see the output, compare it with the expected file, and see schema
errors and `xsl:message` output. The CLI and the command bar's Run tests already ran cases through `ProjectPipeline.TestMappingAsync`.

## Decision

- **One runner.** The page does not run anything itself. `WorkspaceState.RunTestCasesAsync(mappingId, onlyCases, includeSuggested)` calls
  `ProjectPipeline.TestMappingAsync`, which gained an optional case filter. The command bar's Run tests is the same call for every
  mapping, all cases, approved rules only (as the CLI).
- **Structured results (`TestRuns`).** Each case's last result is kept per circuit with the definition it ran against, whether suggested
  rules were included, and whether the mapping was ejected. "Run all" replaces a mapping's results; "run one" replaces only that case.
  The PASS/FAIL lines in the diagnostics panel are made from the same run, so the earlier behaviour is unchanged (a preview run adds "(preview)").
- **Honest labels.** A run with "Include suggested rules" is a **preview** and says so on the list and the detail; the command bar never
  includes them. A result whose definition is no longer the mapping's current one is **stale**. For an ejected mapping the toggle is hidden
  (the file runs as it is) and failures carry no rule.
- **Diff is display, pass/fail is the runner's.** Pass/fail comes from the XML-aware comparison in `TestRunner`. The diff editor shows
  both sides parsed securely and written the same way (layout whitespace between elements dropped, declaration omitted), so a passing case
  does not look red because of indentation. A side that is not well-formed XML is shown as it is. With no expected file only the output is shown.
- **Markers.** Diagnostic line numbers refer to different documents: stylesheet lines (ZS4002, ZS4003), output lines (ZS4005), input lines
  (ZS4007). Only ZS4005 is drawn on the output editor. Others are listed with their rule, and compile errors point to the XSLT tab.
- **`DiffEditor.razor`** joins `CodeEditor.razor` as the only code that touches BlazorMonaco. It creates its two models once with its own
  addresses and replaces their text; it disposes them with the component. Failing editor calls are swallowed, as in `CodeEditor`.
- **"All fixture test cases can run from the UI".** The 12 scenario folders are not projects. A test makes each one a project (folder
  copy, a manifest, `source.xml` and `expected-output.xml` as `tests/<id>/case-01`) and runs it through the same call as the Run all button;
  all pass. The customer-integration project is also clicked through in bUnit.

## Not built

- Creating or editing test cases in the UI (cases are files under `tests/<mapping id>/`).
- Showing the stylesheet line of a runtime error inside the XSLT tab from this page (the rule is shown; open the XSLT tab).
- Rendering in a real browser was not checked: the diff editor, markers and layout are tested through service state and bUnit only.
