# 0014: XSLT workspace, overrides and eject

- Status: accepted
- Date: 2026-12-23
- Milestone: M5 (PR A)

## Context

M5 adds the XSLT workspace: see the generated stylesheet, change one template by hand (an override), or leave Zoat Studio
altogether (eject). The generator, validator and `Overrides` member already existed from M2. Building the screen showed
four gaps in them, and eject needed a place to record that a mapping is no longer generated.

## Decision

**The editor.** BlazorMonaco 3.5.0 (approved 2026-12-23). It bundles Monaco in its own static assets, so the app loads nothing from a
CDN; the three scripts are in `App.razor` before the Blazor script. Only `CodeEditor.razor` (and from PR B `DiffEditor.razor`) touch it; the rest of the app and the
tests use plain values (text, markers, line ranges). Markers, tints and scrolling are decoration, so a failing call there is swallowed
and cannot break the page.

**The page (`/xslt`, `XsltWorkspace`).** The stylesheet is generated in memory from the mapping as it is now, saved or not, and
nothing is written until Generate. A rule list (container and repeat rules, with an "override" badge), the editor with markers and
the overridden templates tinted, and an override panel. Clicking a line selects the rule that owns it (`GenerationResult.RuleAtLine`,
smallest range wins, also used by `TestRunner`); selecting a rule scrolls to its lines unless the cursor is already there.
Compile problems come from the engine (compiled in the background after each generation) and carry the owning rule.
"Include suggested rules" previews suggestions (warning ZS3005 marks each).

**Overrides.** `RuleOverrides.Set / Remove / GeneratedTemplate` are pure functions over the definition, like `RuleReview`.
- "Override this template" copies the template the generator writes for that rule, cut from a stylesheet made *without* that
  rule's override, with the prefixes the definition declares left off (fragments are read with them declared) and the trace
  comments kept. The copy is stored in the definition at once; it survives regeneration and AI merges (`MappingMerger` keeps overridden rules).
- Editing is a draft in the service, applied with a button. Regenerating never writes into the draft, so typing is not overwritten;
  the draft reloads only when the selected rule changes or the stored override changes some other way.
- Only container and repeat rules have a template (ZS2027); a fragment must be one `xsl:template` with `mode` equal to the rule id (ZS2028).

**Changes to the generator and fragment reading, found by round-tripping every fixture scenario** (override every template with its own
generated text and require the same output):
1. A rule's templates below an overridden rule are still written, so the fragment can call them with `xsl:apply-templates mode="…"`.
   Before, copying a parent template produced a call to a mode that no longer existed and output silently went missing.
   The unused ones are harmless. Templates are queued in the same order, so output stays deterministic.
2. The `zs-replace` helper is also written when an override calls it.
3. Fragments keep whitespace in `xsl:text` (it was dropped: `<xsl:text> </xsl:text>` lost its space) and drop layout whitespace
   as an XSLT processor does. The fragment is now parsed once into an element and written from it.
4. With trace comments off, an override's line range collapsed to its last line, so a compile error inside it mapped to no rule.

**Eject.** One way, as in the guide. `ProjectPipeline.EjectAsync` writes the mapping's current XSLT, overrides included, to
`ejected/<id>.xslt` with a header saying it is maintained by hand, then records it in the **project manifest**
(`ejected: { "<id>": "ejected/<id>.xslt" }`), and saves the project. The mapping definition and its JSON Schema are unchanged. The member
is omitted until something is ejected, so existing manifests keep their bytes. It never overwrites an existing file (ZS2062), and
refuses a mapping that does not generate or is already ejected (ZS2063).
- Generate (Web and CLI) leaves an ejected mapping alone and says so. Run tests (Web and CLI) runs the ejected file; a missing file is ZS2062.
- The XSLT tab shows the file read-only with engine problems; the Mapping tab shows a banner; the explorer lists "Ejected XSLT".
- The confirmation is an inline step (button, then "Eject" or "Cancel") rather than a modal: the same two-step choice, and testable.
- Not built: undoing an eject (edit the manifest and delete the entry), or editing the ejected file in the browser.

## Consequences

- Overriding a parent no longer hides the templates of its container children, so a copied template always works.
- A hand-edited override is only checked for shape and by the engine; its XPath is not checked against the schemas.
- The view of an ejected file is read when the tab opens or the mapping changes, not watched.
- Monaco rendering, tints, markers and cursor-to-rule selection have been tested only through the service state (bUnit), not in a real browser.
