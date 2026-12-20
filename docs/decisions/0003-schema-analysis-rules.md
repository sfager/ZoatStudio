# 0003: Schema analysis rules

- Status: accepted
- Date: 2026-12-19
- Milestone: M1

## Context

The guide fixes the `SchemaModel` shape and the broad rules for XSD and sample analysis, but leaves several details open.
They decide what the golden outlines look like, so they are written down here.

## Decision

- **XSD walk.** The reader walks the compiled schema object model (`ContentTypeParticle`, `AttributeUses`), so extension,
  restriction, `ref`, groups and attribute groups are already resolved. Effective cardinality is the product of the
  enclosing particles. Members of a `choice` with more than one alternative get `MinOccurs = 0` and `IsChoice = true`.
- **Recursion.** A node is recursive when its complex type is already on the current branch (reference identity). It is
  kept, flagged, and not expanded.
- **Root.** An explicit root name wins. Otherwise the global elements that no other element references are candidates; the
  first in declaration order (file, line, column) is used, with ZS1006 when there are several.
- **Imports.** `xs:import` and `xs:include` read only from the folder of the XSD file. With no folder, nothing is read.
- **Order.** Attributes come first, then child elements. Elements follow declaration order (XSD, base type first) or first appearance (samples). Attributes from an XSD follow the compiled schema's attribute table, which lists a derived type's own attributes before inherited ones; samples use first appearance.
- **Types from samples.** `true`/`false` is boolean; an integer that fits `Int32` is `xs:int` (so `0` and `1` are int, not
  boolean); other numbers are `xs:decimal`; `yyyy-MM-dd` (optional zone) is `xs:date`; ISO date-time is `xs:dateTime`;
  everything else is `xs:string`. int plus decimal widens to decimal silently. Any other disagreement gives `xs:string`
  and ZS1007. Elements that contain other nodes have an empty `DataType`.
- **Repeating, optional (samples).** An element repeats if it occurs more than once under any one parent instance. It is
  optional if some parent instance lacks it (this extends the guide's "any sample lacks it" to every parent instance).
- **Prefixes.** The document's own non-empty prefix is kept when free; otherwise `ns0`, `ns1`... in order of first use. A
  default namespace therefore gets a generated prefix, because XPath needs one.
- **Merge.** With an XSD and samples, the XSD gives structure and types; samples add `SampleValues` only. Sample nodes
  absent from the XSD are ignored with ZS1009.
- **Outline.** `\n` line endings always. A container merges with its only child (`Orders/Order`) when it is an element with a
  single element child, no attributes and at most one occurrence, and is not a choice member, recursive, or holding
  samples or facets. Merged cardinality is the product of the minimums and the child's maximum. Notes appear in the
  order `repeating`, `choice`, `recursive`, `one of:`, `e.g.` and show at most 3 sample values, strings quoted. If the
  model has namespaces, `xmlns:` lines and a blank line come first.
- **Unreadable input.** Reader exceptions never escape: a DOCTYPE becomes ZS1002, anything else ZS1001.

## Consequences

Outlines are stable and short. Choices above that disagree with later milestones can be revisited by regenerating the
golden files (`ZOATSTUDIO_UPDATE_GOLDEN=1`) and recording a new ADR.
