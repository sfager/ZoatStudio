# 0004: Fixture layout for schema-only cases

- Status: accepted
- Date: 2026-12-19
- Milestone: M1

## Context

M2 is done when every scenario under `tests/Fixtures/scenarios/` has a hand-written mapping that generates, runs and
matches. M1 needs fixtures for `xs:choice`, type extension, recursive types, facets and DTD rejection, which have no
mapping to go with them.

## Decision

- Scenarios that the guide already names (`nested-restructure`, `attributes-elements`, `repeating-collection`, `namespaces`)
  hold their M1 source files and golden outlines (`outline.<xsd|xml|xsd+xml>.txt`). M2 adds the rest of each scenario.
- Schema-only cases live in `tests/Fixtures/schemas/<name>/` and security inputs in `tests/Fixtures/security/`. They are
  not scenarios, so M2 does not owe them mappings.
- `.gitattributes` forces LF so golden files compare equally on Windows.

## Consequences

M2's scope stays as the guide states it.
