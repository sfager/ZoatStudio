# 0007: Shape of generated XSLT

- Status: accepted
- Date: 2026-12-20
- Milestone: M2

## Context

The generator must be deterministic, readable, and traceable from an XSLT line back to the rule that produced it, so engine
errors can be shown on the rule.

## Decision

- Output is written through `XmlWriter`: UTF-8 without a byte order mark, LF line ends, two-space indent, namespaces sorted.
- Each container and repeat rule becomes one named-mode template (`mode="<rule id>"`), emitted in first-seen order, so
  overrides replace exactly one template.
- Every rule is preceded by `<!-- rule <id> -->`. `LineTrackingWriter` records the first and last line of each rule's output;
  `GenerationResult.RuleLines` carries that map. `TestRunner` maps a compile error line to the smallest enclosing rule.
- Attribute rules are written before element rules inside a container, as XSLT requires.
- Expressions that need instructions (skipEmpty concat, replace, default, lookup, choose) are written into `xsl:variable`s
  named `v1`, `v2`, … in order of use. `replace` uses one recursive `zs-replace` template emitted once.
- An override's template is written in place of the generated one, read through the secure fragment reader. It must be
  exactly one `xsl:template` with `mode` equal to the rule id (ZS2028).
- In a `skipEmpty` concat, a non-empty constant part is always written and always counts as present for separator logic. Only
  data (paths, expressions) is skipped when blank. Found in the first live AI run, where a model wrote `" "` as a part.
- `XslCompiledTransform` is loaded with `XsltSettings.Default`: `document()` and script stay disabled.

## Consequences

- Golden files are small and stable; any change in output is a visible diff.
- The `v1…` numbering means adding a rule can renumber later variables in the same template, which shows up in golden diffs.
