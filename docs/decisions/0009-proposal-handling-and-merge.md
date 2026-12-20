# 0009: How AI proposals are read, checked and merged

- Status: accepted
- Date: 2026-12-20
- Milestone: M3

## Context

The guide fixes the flow (parse, repair once, check paths, set status, merge) but leaves the details open. Model replies are
untrusted and often almost right, and a re-run must never disturb the user's work.

## Decision

**Reading the reply**
- The prompt asks for the complete mapping, not only the new rules. The first live run showed that "return only the new
  rules" made a small model send the root container and new leaves side by side, with no container between them. The merger
  already ignores proposals for targets that approved or user rules cover, so asking for everything is safe.
- The JSON is taken from the first `{` to the last `}`, which removes code fences and prose. The drafter does the same for XML.
- Before validation the code overwrites `id`, `status` and `origin`, and clamps `confidence` to 0..1. A model that sends them
  anyway costs nothing, and does not trigger a repair request.
- `ai-mapping-proposal.schema.json` copies the rule and expression definitions of the mapping schema. Differences, enforced by a
  test: a rule's `id` is optional, and a function `name` is any string, so an unknown function drops one rule (ZS5011) instead
  of failing the whole reply. It uses only the keywords the hand-written validator supports and is checked by both validators.
- A reply that is not exactly one root container for the target root (a flat list of rules is the most common model mistake,
  seen in the first live run) is treated like a parse error: one repair request quotes the problem. If the second reply also
  fails, ZS5001 and no rules.

**Checking rules**
- Rule ids are assigned by code: `ai-` and a slug of the target path, with a number added on collision.
- The proposal is validated as a definition of its own by the same `MappingValidator` used for user rules, with the existing
  parameters and lookup tables. A rule with an error is dropped with its children and reported as ZS5010 (path), ZS5011
  (function), ZS5012 (XPath, version) or ZS5013 (other). Nothing is written when no single usable root remains.
- Namespaces: a prefix shown to the model in the outline but not declared in the definition is added to the definition, so the
  rules the model writes resolve.

**Merging**
- Rules are matched by target path (the chain of target names), never by id.
- Approved rules and user rules are kept exactly; a proposal for a target they cover is dropped. Rejected rules stay and the
  target is not proposed again. Earlier AI suggestions are replaced, except a suggested container that still holds a kept rule
  or has an override. Suggested rules with origin `user` are not touched.
- New rules are placed in target schema order, because generated output must follow it.
- `unmappedSource` and `unmappedTarget` are merged into `unmapped` (only paths that exist). `questions` are returned to the
  caller and not stored.
- Re-running with the same reply gives identical bytes.

**Live-run findings (qwen3.5:4b on local Ollama, 2026-12-20)**
- Customer to Person from an empty mapping: the recursive JSON Schema as `format` gave only the root rule (hence JSON mode by
  default); "return only new rules" gave a flat list (hence "complete mapping"); a flat list now triggers the repair request.
- Without a hint the model omitted `context: "Address"` on `Location`, so `Street` and `City` did not resolve and the checks
  dropped both with ZS5010. With a one-line hint ("Location needs context Address") all five rules came back valid, and
  generation and the sample test produced the expected output apart from the extra suggested `CityName`.
- The checks are what made a weak model safe to use: nothing invalid reached the definition.

**Large schemas**
- Splitting a schema of more than 400 nodes into one request per top-level target subtree is **not built in M3**. Such
  schemas are analyzed in one request and the analyzer warns (ZS5020). The split is analyzer logic and is recorded as
  future work for M4, when the UI shows the progress.

## Consequences

- Hallucinated and invalid rules are visible as warnings and never reach the definition.
- A prompt change after release bumps the prompt version in the file name and in the log. `mapping-analysis.v1` was edited in
  place after the first live run because it had not shipped.
- The `repeat` rule with a value (ADR 0006) is allowed in proposals as well.
