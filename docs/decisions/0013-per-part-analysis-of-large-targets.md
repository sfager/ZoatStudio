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

- Large targets get one request per part, so a run takes longer and costs more. The analyzer reports each part before its
  request (`MappingAnalysisOptions.Progress`, `AnalysisProgress(Part, Parts, Description)`): the Web command bar shows
  "Analyzing with AI (part 2 of 9)" next to Cancel, and the CLI prints a line per part. A one-part run reports nothing visible.
- Parts do not see each other, so the model can propose the same container twice with different contexts; the join keeps the
  first one's settings.
- Live run (2026-12-22, local Ollama, `qwen3.5:9b`, a synthetic 453-node target): two requests, 8.5 minutes, one joined `Person` rule
  with rules from both parts, none dropped, four questions. The model also mapped meaningless filler fields (`Field8_01`...) to
  source paths at confidence 0.7 to 0.9; the checks cannot catch that, so review is what keeps it out. `deepseek-r1:8b` did not
  finish its first request in 10 minutes. A timeout used to look like a cancellation and print nothing; it is now ZS5002.
- Tests use the fake client and a small limit.
