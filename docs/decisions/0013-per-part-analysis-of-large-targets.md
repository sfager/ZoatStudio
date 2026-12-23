# 0013: Analyze a large target in parts

- Status: accepted
- Date: 2026-12-22
- Milestone: M4 (PR C)

## Context

A target schema of more than 400 nodes does not fit well in one request: small models lose parts of the outline and the
reply gets long. ADR 0009 deferred the split and warned with ZS5020 instead. The guide (Analysis) says large schemas are
analyzed per top-level target subtree, with the full source outline each time.

## Decision

- **When:** the target has more than 400 nodes (`MappingAnalyzer.LargeSchemaNodeCount`). The limit can be set in the
  constructor for tests. Smaller targets still use one request, exactly as before.
- **How the target is cut:** `Partition` walks the target in schema order and packs sibling subtrees into parts of at most
  400 nodes. A subtree that is too big on its own is cut again, so a wrapper element with one huge child still works. Every
  part keeps the elements above it, so its paths and rules mean the same as in the whole schema. Nothing in the schema or
  the prompt template changes, so the prompt version stays `mapping-analysis.v1`. A hint line tells the model it is looking at
  part N of M.
- **Source:** the whole source outline goes with every request. A source over 400 nodes still gets ZS5020, now worded for the
  source only.
- **Checks:** each part is checked on its own against its part of the target (the same drop rules, ZS5010-5013). The
  surviving rules are joined: rules for the same target container become one, with their children in part order, and ids are
  assigned again from the paths. The merge with the existing definition is unchanged and runs once.
- **Failures:** a provider failure in any part stops the run and returns no definition (ZS5002, naming the part). A reply that
  stays unusable after the repair request loses only that part (ZS5001 naming it); the other parts are kept.
- **Unmapped source paths** are not taken from a split run: a part cannot know what another part used, so it would list
  paths that are mapped elsewhere. Unmapped target paths are kept.
- **Reporting:** ZS5022 (Info) says how many requests were made. The run log has one record per request.

## Consequences

- Large targets get one request per part, so a run takes longer and costs more. The Web app still shows only the busy label
  and Cancel; per-part progress is not built.
- Parts do not see each other, so the model can propose the same container twice with different contexts; the join keeps the
  first one's settings.
- Not run against a live model with a real 400-node schema; the tests use the fake client and a small limit.
