# 0011: Mapping editor, drop semantics and the Save gate

- Status: accepted
- Date: 2026-12-21
- Milestone: M4 (PR B1)

## Context

The Mapping workspace lets a user build a mapping by dragging source nodes onto target nodes and editing rules in an inspector. Every
edit must give a definition that the generator and the mapping schema accept, and the user must never need to edit JSON.

## Decision

1. **All edits are plain functions** in `MappingEditor` (`ZoatStudio.Mapping`): map a node (drop), add a blank rule, update a rule,
   set the node type, set the value, remove a rule. They return `EditResult`: the new definition, or the unchanged one with a
   diagnostic (ZS2054-ZS2057). `MappingWorkspace` (Web) stores the result and shows a refusal; components call it and hold no
   mapping logic. The source and target models are analysed in `MappingWorkspace`, cached per mapping and file version.
2. **Paths are relative to the source context.** A rule's context is `forEach` for a repeat and `context` for the others
   (`RuleContexts`, used by both the validator and the editor, so they cannot disagree). A drop writes the path from the context
   the new rule runs in (`..` steps where needed). The editor resolves the path it wrote with `SchemaPathResolver` and refuses
   the drop if it does not lead back to the same node. If a parent context cannot be resolved (a predicate), the drop is refused
   (ZS2056); no path is guessed. A property test checks every source/target pair in every fixture scenario.
3. **Namespaces:** a URI the definition does not declare yet is added under the model's prefix, or a numbered variant when that
   prefix means something else on the other side (so ZS2019 cannot appear).
4. **Where a rule goes:** missing ancestors are created as container rules (target = the node name, no context). Children are
   inserted in target schema order, attributes first, so the output validates against an `xs:sequence`. A target that already has a
   rule is updated, not duplicated (its id, notes and children stay; status becomes approved, origin user, confidence and rationale are
   cleared because the user has replaced them). Ids are `r-` plus the target path in lower case, unique.
5. **What a drop creates:**

   | Source | Target | Rule |
   | --- | --- | --- |
   | single value | single leaf element | `element` with a `path` value |
   | single value | attribute | `attribute` with a `path` value |
   | node with children | node with children, once | `container` whose `context` is the path |
   | repeating | repeating | `repeat` with `forEach`; `value` `.` when the target is a simple element |
   | single | repeating | `repeat` over the one node (a list of one item) |
   | repeating | not repeating | **refused (ZS2055)**: it would silently take the first item, or produce many |
   | value / children mismatch | | refused (ZS2054) |

   Choosing which item to take from a repeating source is a deliberate act: set the path by hand in the inspector.
   An element that has both attributes and text (simple content with attributes) counts as having children, so a drop onto it
   makes a container; setting its text is not supported by drops yet.
6. **Save gate:** before writing, every mapping is checked against the mapping JSON Schema (`ProjectStore.CheckBeforeSave`). Mid-edit
   states such as an empty path or an empty function name would be written but could not be opened again. If any fails, Save is
   refused with ZS2053 and the violations, and no file is written. Semantic problems (a path that does not exist) do not block
   saving: work in progress can be saved. Editor defaults are schema-valid (a new function gets a real name and the right number
   of arguments), and "parameter" and "lookup" are offered only when the definition declares one.
7. **Trees:** the rule tree is the target schema annotated with the rules (`RuleTreeBuilder`). Unmapped nodes stay visible as drop
   targets, and a rule whose target is not in the schema is shown as an orphan so it can be selected and removed. MudBlazor's
   `MudTreeView` is not used: plain list markup gives the drag and drop handlers and the lazy rendering (children are created only
   when a node is open; a schema over 1,000 nodes starts collapsed) with less code. The dragged node is kept in
   `MappingWorkspace`, not in the browser's data transfer. Every drop target has `ondragover:preventDefault`, which a real
   browser needs and bUnit does not. Selecting a source node and a target node and pressing "Map" does the same as a drag.
8. **Inspector forms are plain HTML controls**, one recursive component for value expressions.

## Consequences

- A user can build Customer to Person from empty without editing JSON. `BuildFromEmptyTests` does it through the editor, saves,
  reopens, generates and runs the project's test case; one bUnit test does it through the UI.
- The fixture's expected output has no `CityName` because its `r-city` rule is only suggested, and test runs exclude suggested
  rules. A mapping built by hand has every rule approved, so mapping City gives a `CityName` too (tested in a copy; the fixture's
  expected file is unchanged). The approved rules of the fixture are the definition of the fixture's expected output.
- Not covered: drag and drop in a real browser (bUnit cannot show it), undo, and highlighting a rule's source nodes. Dropping onto an
  existing container changes its context but leaves its children's relative paths alone; the validator reports any that break.
- A mapping needs a schema or at least one sample on each side (ZS2059). The New mapping form lets you pick both, fills in the root
  element from what you picked, and the Mapping page has a "Documents of this mapping" panel to change them later, which also
  repairs a mapping that has none (it would otherwise show ZS1010).
- Found by the gate: the Project page allowed a new mapping with empty root elements, which would have saved a file that could not
  be reopened. Now refused (ZS2058).
