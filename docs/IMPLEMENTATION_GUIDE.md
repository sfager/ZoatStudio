# Zoat Studio implementation guide for Claude Code

Stephen Fager · exported 2026-12-19 from the Claude Doc "Zoat Studio implementation guide for Claude Code"

## Purpose and scope

Zoat Studio is an XML transformation IDE: a user maps a source XML structure to a different target structure, the mapping is saved as a JSON **Mapping Definition**, and a deterministic compiler turns that definition into XSLT. AI proposes mappings; it never writes the XSLT.

The user can describe the target in three ways: a sample target XML document, a target XSD, or a plain-language description that the AI turns into a draft target structure for the user to confirm.

### Goals for v1

1. Load source and target definitions (XML samples, XSD) and show them as trees.
2. Propose source-to-target mappings with AI, each with a confidence score and a rationale.
3. Let the user create, edit, approve and reject mappings without writing XSLT.
4. Generate readable XSLT 1.0 or 2.0 from the Mapping Definition.
5. Allow hand-written XSLT overrides for single target elements, kept safe when the mapping is regenerated.
6. Run the XSLT against sample inputs, validate the output against the target XSD, and compare it with expected output.
7. Keep all work in a project folder that can be put under version control.
8. Run locally as a web app on Windows, macOS and Linux.

### Out of scope for v1

- Non-XML sources or targets (JSON, CSV, EDI).
- Turning an existing XSLT file back into a Mapping Definition.
- Batch processing, hosted multi-user deployment, and XSLT 3.0 output.
- A packaged desktop installer (milestone 6 prepares for it but does not ship it).

## Working rules for Claude Code

Claude Code builds this one milestone at a time (see Milestones), and a milestone counts as done only when its acceptance criteria pass in `dotnet test`.

### Before writing code

1. Save this guide as `docs/IMPLEMENTATION_GUIDE.md` in the repository.
2. Create a root `CLAUDE.md` that repeats the non-negotiable rules below and points to the guide.
3. Read the whole guide once, then re-read the section for the component being built.

### Non-negotiable rules

- **The Mapping Definition is the source of truth.** The AI produces Mapping Definitions, never XSLT. The XSLT generator is the only component that writes XSLT, except for user overrides.
- **The generator is deterministic.** The same definition and options always produce byte-identical XSLT.
- **Dependencies point inward.** `ZoatStudio.Core` references nothing else in the solution and no UI, AI or engine packages.
- **No live AI calls in tests.** Use a fake chat client with recorded responses.
- **Secure XML reading everywhere.** Set `DtdProcessing.Prohibit` and `XmlResolver = null` on every `XmlReader`, and keep `document()` and script disabled in `XslCompiledTransform`.
- **No new NuGet packages** beyond those named in this guide without asking the user first.
- **Ask before changing the Mapping Definition format.** It is a published contract with a JSON Schema and a version number.

### Code conventions

- .NET 10, C# latest, `<Nullable>enable</Nullable>`, `<TreatWarningsAsErrors>true</TreatWarningsAsErrors>`, file-scoped namespaces.
- Central package management (`Directory.Packages.props`) and shared settings in `Directory.Build.props`.
- Immutable `record` types for models. Async methods take a `CancellationToken` as their last parameter.
- Errors that users can fix are returned as `Diagnostic` values, not thrown.
- Tests use NUnit and the Arrange / Act / Assert pattern, named `Method_Scenario_ExpectedResult`.
- Record each significant design choice as a short ADR in `docs/decisions/NNNN-title.md`.

## Technology stack and key decisions

The whole product is C# on .NET 10. A Blazor UI runs on a local ASP.NET Core server, and all processing sits in UI-independent class libraries, so a desktop shell or a hosted version can be added later without a rewrite.

| Concern | Choice | Notes |
| --- | --- | --- |
| Runtime | .NET 10 | Pin the SDK in `global.json` |
| Host | ASP.NET Core on Kestrel, `http://localhost:5000` | Bind to loopback only |
| UI | Blazor Web App, Interactive Server render mode | Gives direct access to services, with no API layer needed in v1 |
| Desktop shell | .NET MAUI Blazor Hybrid (BlazorWebView) | Added after M6; keep UI components in a Razor class library so the web host and the MAUI shell share them |
| UI components | MudBlazor | Trees, tabs, dialogs, data grids |
| Code editor | Monaco through `BlazorMonaco` | XML/XSLT syntax highlighting, diagnostics markers |
| XML and XSD | `System.Xml`, `System.Xml.Linq`, `XmlSchemaSet` | Built in |
| XSLT 1.0 engine | `XslCompiledTransform` | Built in |
| XSLT 2.0 engine | XmlZoat local NuGet package, through an adapter | Stephen’s own library; see Transformation engines |
| AI | `Microsoft.Extensions.AI` (`IChatClient`) | One abstraction for OpenAI, Azure OpenAI, Anthropic and Ollama; Ollama is the default |
| Persistence | JSON files in a project folder | Friendly to diffs and Git; no database |
| Command line | `System.CommandLine` | Headless generation and testing |
| Tests | NUnit, bUnit for components |  |

### Key decisions

1. **Intermediate representation.** AI and users both edit a Mapping Definition; a compiler turns it into XSLT. This lets users map without knowing XSLT, lets the AI re-run without destroying hand-written work, and allows validation before any code exists.
2. **The AI sees schema models, not documents.** The analyzer extracts structure, types, cardinality and a few sample values, then sends a compact outline. This keeps prompts small and keeps data private.
3. **Pluggable engines.** XSLT execution sits behind `IXsltEngine`, selected by the XSLT version in the definition.
4. **Overrides, not ejection.** A user can replace the generated template for one target element with hand-written XSLT. The override is stored in the definition and survives regeneration. A one-way “eject to XSLT” exists for users who want to leave Zoat Studio entirely.
5. **Project-oriented.** Each project is a folder holding schemas, samples, mappings, expected outputs and generated XSLT, in the style of Visual Studio or XMLSpy.
6. **Generator before AI.** The deterministic generator is built and tested before the AI analyzer, so AI output has a proven target from day one.

The diagram below shows how data moves through these components.

Data flow, in short: source and target files → `ZoatStudio.Schema` (SchemaModel) → `ZoatStudio.AI` (suggested rules) → Mapping Definition, edited and approved in the mapping editor → `MappingValidator` → `XsltGenerator` (the only writer of XSLT) → `IXsltEngine` → output validation and `TestRunner`.

The user approves AI suggestions in the mapping editor. Validation results flow back to the editor as diagnostics.

## Solution structure

The solution has ten `src` projects with one-way dependencies. The engine adapter for XmlZoat is a separate project, so the rest of the solution builds without it.

```text
ZoatStudio/
├── global.json
├── Directory.Build.props
├── Directory.Packages.props
├── ZoatStudio.slnx
├── CLAUDE.md
├── docs/
│   ├── IMPLEMENTATION_GUIDE.md
│   └── decisions/
├── schemas/
│   └── mapping-definition.schema.json
├── src/
│   ├── ZoatStudio.Core/              # models, Mapping Definition, diagnostics, interfaces
│   │   ├── Mapping/
│   │   ├── Schema/
│   │   ├── Diagnostics/
│   │   └── Abstractions/
│   ├── ZoatStudio.Schema/            # XSD and XML-sample analysis into SchemaModel
│   │   ├── XsdSchemaReader.cs
│   │   ├── SampleSchemaInferrer.cs
│   │   ├── SchemaModelMerger.cs
│   │   └── SchemaOutlineWriter.cs   # compact text outline for the AI
│   ├── ZoatStudio.Mapping/           # validation, serialization, merge of definitions
│   │   ├── MappingSerializer.cs
│   │   ├── MappingValidator.cs
│   │   └── MappingMerger.cs
│   ├── ZoatStudio.Generator/         # Mapping Definition -> XSLT
│   │   ├── XsltGenerator.cs
│   │   ├── Emitters/                # Xslt10Emitter, Xslt20Emitter
│   │   └── Functions/               # built-in function library
│   ├── ZoatStudio.Engines/           # IXsltEngine, XslCompiledTransform, test runner, output validation
│   ├── ZoatStudio.Engines.XmlZoat/   # XSLT 2.0 adapter over XmlZoat
│   ├── ZoatStudio.AI/                # IChatClient-based analyzer, prompts, response repair
│   │   ├── Prompts/                 # versioned embedded resources
│   │   ├── MappingAnalyzer.cs
│   │   └── TargetSchemaDrafter.cs
│   ├── ZoatStudio.Projects/          # project folder load/save, settings
│   ├── ZoatStudio.Pipeline/          # generate, compile and test a project's mappings (shared by CLI and Web; ADR 0010)
│   ├── ZoatStudio.Cli/               # zoatstudio analyze | generate | test
│   └── ZoatStudio.Web/               # Blazor app
│       ├── Components/
│       ├── Workspaces/
│       └── wwwroot/
└── tests/
    ├── ZoatStudio.Schema.Tests/
    ├── ZoatStudio.Mapping.Tests/
    ├── ZoatStudio.Generator.Tests/   # golden-file tests
    ├── ZoatStudio.Engines.Tests/
    ├── ZoatStudio.AI.Tests/
    ├── ZoatStudio.Web.Tests/         # bUnit
    ├── ZoatStudio.Integration.Tests/ # definition -> XSLT -> run -> compare
    └── Fixtures/                    # shared scenarios (see Testing strategy)
```

| Project | May reference |
| --- | --- |
| Core | nothing in the solution |
| Schema, Mapping, Generator | Core |
| Engines, Engines.XmlZoat | Core (+ XmlZoat package or project) |
| AI | Core, Schema, Mapping, `Microsoft.Extensions.AI` |
| Projects | Core, Mapping |
| Cli, Web | any of the above |

Add an architecture test in `ZoatStudio.Integration.Tests` that fails if `ZoatStudio.Core` gains a reference to another solution project.

## Mapping Definition format

A Mapping Definition is a JSON file (`*.mapping.json`, format version `1.0`) whose rule tree mirrors the target document. Each rule says how one target element or attribute is produced. The generator walks this tree from top to bottom.

### Example: Customer to Person

```json
{
  "$schema": "../../schemas/mapping-definition.schema.json",
  "formatVersion": "1.0",
  "id": "customer-to-person",
  "name": "Customer to Person",
  "source": {
    "root": "Customer",
    "namespaces": {},
    "schemaRef": "schemas/customer.xsd",
    "sampleRefs": ["samples/source/customer-1.xml"]
  },
  "target": {
    "root": "Person",
    "namespaces": {},
    "schemaRef": null,
    "sampleRefs": ["samples/target/person.xml"]
  },
  "output": { "xsltVersion": "1.0", "indent": true, "encoding": "UTF-8", "traceComments": true },
  "parameters": [],
  "lookupTables": [],
  "rules": [
    {
      "id": "r-person",
      "target": "Person",
      "node": "container",
      "context": "/Customer",
      "children": [
        {
          "id": "r-fullname",
          "target": "FullName",
          "node": "element",
          "value": {
            "kind": "concat",
            "separator": " ",
            "parts": [
              { "kind": "path", "path": "FirstName" },
              { "kind": "path", "path": "LastName" }
            ]
          },
          "status": "approved",
          "origin": "ai",
          "confidence": 0.94,
          "rationale": "Target holds a full name; source splits first and last name."
        },
        {
          "id": "r-location",
          "target": "Location",
          "node": "container",
          "context": "Address",
          "emitWhen": "Address",
          "children": [
            { "id": "r-street", "target": "StreetAddress", "node": "element",
              "value": { "kind": "path", "path": "Street" }, "status": "approved", "origin": "user" },
            { "id": "r-city", "target": "CityName", "node": "element",
              "value": { "kind": "path", "path": "City" }, "status": "suggested", "origin": "ai",
              "confidence": 0.88, "rationale": "City and CityName hold the same data." }
          ]
        }
      ]
    }
  ],
  "unmapped": { "source": ["/Customer/@id"], "target": [] },
  "overrides": []
}
```

### Rule fields

| Field | Required | Meaning |
| --- | --- | --- |
| `id` | yes | Stable identifier, unique in the file; used by overrides, diagnostics and trace comments |
| `target` | yes | Target node name, relative to the parent rule; prefix `@` for attributes; QName with a declared prefix for namespaces |
| `node` | yes | `element`, `attribute`, `container` or `repeat` |
| `value` | for `element`, `attribute`; for `repeat` without children | A value expression (below). On a `repeat` rule it gives the text of each item, for repeating simple elements |
| `context` | no | Source XPath that becomes the context node for children; relative to the parent context |
| `forEach` | for `repeat` | Source XPath selecting the items; one target node is produced per item |
| `sort` | no | For `repeat`: list of `{ "by": xpath, "order": "asc" or "desc", "dataType": "text" or "number" }` |
| `emitWhen` | no | XPath test; the node is produced only when it is true |
| `children` | for `container`, `repeat` | Child rules, in target document order |
| `status` | no, default `approved` | `suggested`, `approved` or `rejected`; rejected rules are not generated |
| `origin` | no, default `user` | `ai` or `user` |
| `confidence`, `rationale` | AI rules | 0 to 1, and one sentence of reasoning |
| `notes` | no | Free text from the user |

### Value expressions

Each expression is an object with a `kind` discriminator. Expressions nest, so a `concat` part can be a `func`.

| Kind | Fields | Example meaning |
| --- | --- | --- |
| `path` | `path` | Value of a source node, relative to the current context |
| `const` | `value` | A fixed string |
| `param` | `name` | A stylesheet parameter |
| `concat` | `parts[]`, `separator?`, `skipEmpty?` | Join parts; `skipEmpty` drops empty parts so no double separators appear |
| `func` | `name`, `args[]` | Built-in function: `upper`, `lower`, `trim`, `substring`, `replace`, `padLeft`, `formatNumber`, `round`, `formatDate`, `default` |
| `lookup` | `table`, `key`, `default?` | Translate a code with a lookup table |
| `choose` | `when[] { test, value }`, `otherwise?` | Conditional value |
| `xpath` | `expression` | Raw XPath, checked against the output XSLT version |

### Other top-level members

- `parameters`: `{ "name", "type", "default" }` entries that become `xsl:param`.
- `lookupTables`: `{ "name", "entries": { "US": "USA" }, "default" }`.
- `unmapped`: source and target paths the user or AI has seen and left unmapped on purpose, so the UI stops flagging them.
- `overrides`: `{ "ruleId", "xslt", "updatedAt" }`; the XSLT fragment replaces the generated template for that rule and its children.

Paths in rules are relative to the nearest `context` or `forEach`. Absolute paths (starting with `/`) appear only in `container` contexts at the root, in `unmapped`, and in diagnostics.

The JSON Schema in `schemas/mapping-definition.schema.json` is authoritative. `MappingSerializer` validates every file against it on load and rejects files with an unknown `formatVersion`.

## Core domain models and interfaces

These types live in `ZoatStudio.Core` and match the JSON format one to one. They are the contract between every other project, so change them only together with the JSON Schema.

### Mapping Definition

```csharp
namespace ZoatStudio.Core.Mapping;

public sealed record MappingDefinition(
    string FormatVersion,
    string Id,
    string Name,
    DocumentSpec Source,
    DocumentSpec Target,
    OutputOptions Output,
    IReadOnlyList<MappingRule> Rules,
    IReadOnlyList<StylesheetParameter> Parameters,
    IReadOnlyList<LookupTable> LookupTables,
    UnmappedPaths Unmapped,
    IReadOnlyList<XsltOverride> Overrides);

public sealed record DocumentSpec(
    string Root,
    IReadOnlyDictionary<string, string> Namespaces,
    string? SchemaRef,
    IReadOnlyList<string> SampleRefs);

public sealed record OutputOptions(
    XsltVersion XsltVersion = XsltVersion.V1_0,
    bool Indent = true,
    string Encoding = "UTF-8",
    bool TraceComments = true);

public enum XsltVersion { V1_0, V2_0 }
public enum RuleNode { Element, Attribute, Container, Repeat }
public enum RuleStatus { Suggested, Approved, Rejected }
public enum RuleOrigin { Ai, User }

public sealed record MappingRule(
    string Id,
    string Target,
    RuleNode Node,
    RuleStatus Status,
    RuleOrigin Origin,
    ValueExpr? Value = null,
    string? Context = null,
    string? ForEach = null,
    IReadOnlyList<SortKey>? Sort = null,
    string? EmitWhen = null,
    IReadOnlyList<MappingRule>? Children = null,
    double? Confidence = null,
    string? Rationale = null,
    string? Notes = null);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "kind")]
[JsonDerivedType(typeof(PathExpr), "path")]
[JsonDerivedType(typeof(ConstExpr), "const")]
[JsonDerivedType(typeof(ParamExpr), "param")]
[JsonDerivedType(typeof(ConcatExpr), "concat")]
[JsonDerivedType(typeof(FuncExpr), "func")]
[JsonDerivedType(typeof(LookupExpr), "lookup")]
[JsonDerivedType(typeof(ChooseExpr), "choose")]
[JsonDerivedType(typeof(XPathExpr), "xpath")]
public abstract record ValueExpr;

public sealed record PathExpr(string Path) : ValueExpr;
public sealed record ConstExpr(string Value) : ValueExpr;
public sealed record ParamExpr(string Name) : ValueExpr;
public sealed record ConcatExpr(IReadOnlyList<ValueExpr> Parts, string Separator = "", bool SkipEmpty = false) : ValueExpr;
public sealed record FuncExpr(string Name, IReadOnlyList<ValueExpr> Args) : ValueExpr;
public sealed record LookupExpr(string Table, ValueExpr Key, string? Default = null) : ValueExpr;
public sealed record ChooseExpr(IReadOnlyList<WhenBranch> When, ValueExpr? Otherwise = null) : ValueExpr;
public sealed record WhenBranch(string Test, ValueExpr Value);
public sealed record XPathExpr(string Expression) : ValueExpr;
```

`SortKey`, `StylesheetParameter`, `LookupTable`, `UnmappedPaths` and `XsltOverride` follow the JSON members of the same name. Use one shared `JsonSerializerOptions` with camelCase names and lower-case string enums; a custom converter writes `XsltVersion.V1_0` as `"1.0"`.

### Diagnostics

```csharp
namespace ZoatStudio.Core.Diagnostics;

public enum Severity { Info, Warning, Error }

public sealed record Diagnostic(
    Severity Severity,
    string Code,          // ZS1xxx schema, ZS2xxx mapping, ZS3xxx generator, ZS4xxx engine, ZS5xxx AI
    string Message,
    DiagnosticLocation? Location = null);

public sealed record DiagnosticLocation(
    string? File = null, int? Line = null, int? Column = null,
    string? RuleId = null, string? Path = null);
```

Keep a table of every code with its meaning in `docs/diagnostics.md`.

### Service interfaces

```csharp
namespace ZoatStudio.Core.Abstractions;

public interface ISchemaAnalyzer
{
    Task<SchemaResult> AnalyzeAsync(SchemaInput input, CancellationToken cancellationToken);
}

public interface IXmlMappingAnalyzer
{
    Task<MappingAnalysis> AnalyzeAsync(
        SchemaModel source, SchemaModel target, MappingAnalysisOptions options,
        CancellationToken cancellationToken);
}

public interface ITargetSchemaDrafter
{
    Task<SchemaDraft> DraftAsync(string description, SchemaModel? source, CancellationToken cancellationToken);
}

public interface IMappingValidator
{
    IReadOnlyList<Diagnostic> Validate(MappingDefinition definition, SchemaModel source, SchemaModel target);
}

public interface IXsltGenerator
{
    GenerationResult Generate(MappingDefinition definition);   // XSLT text + diagnostics + rule-to-line map
}

public interface IXsltEngine
{
    string Name { get; }
    IReadOnlySet<XsltVersion> SupportedVersions { get; }
    Task<CompileResult> CompileAsync(string xslt, CancellationToken cancellationToken);
    Task<TransformResult> TransformAsync(
        ICompiledStylesheet stylesheet, Stream input,
        IReadOnlyDictionary<string, string> parameters, CancellationToken cancellationToken);
}

public interface IProjectStore
{
    Task<ZoatStudioProject> OpenAsync(string folder, CancellationToken cancellationToken);
    Task SaveAsync(ZoatStudioProject project, CancellationToken cancellationToken);
}
```

`GenerationResult` carries a map from rule id to line range in the XSLT, so the UI can jump from a rule to its template and from an engine error back to the rule.

## XML and XSD analysis

`ZoatStudio.Schema` turns every way of describing a document into one `SchemaModel` tree. The UI trees, the validator and the AI all work from this model, never from raw files.

### SchemaModel

```csharp
public sealed record SchemaModel(
    SchemaNode Root,
    IReadOnlyDictionary<string, string> Namespaces,   // prefix -> URI, stable prefixes
    SchemaOrigin Origin);                              // Xsd, Samples, XsdAndSamples, AiDraft

public sealed record SchemaNode(
    string Name,
    string? NamespaceUri,
    string Path,                       // absolute, prefixed: /c:Customer/c:Address/c:City
    SchemaNodeKind Kind,               // Element, Attribute
    string DataType,                   // xs:string, xs:int, xs:decimal, xs:date, xs:dateTime, xs:boolean
    int MinOccurs,
    int? MaxOccurs,                    // null = unbounded
    bool IsChoice,                     // member of xs:choice
    bool IsRecursive,                  // expansion stopped here
    IReadOnlyList<string> SampleValues,
    SchemaFacets? Facets,              // enumeration, pattern, length, min/max
    string? Documentation,             // xs:annotation/xs:documentation
    IReadOnlyList<SchemaNode> Children);
```

### Inputs

1. **XSD.** Load into an `XmlSchemaSet` with a resolver limited to the project’s `schemas/` folder, compile it, and walk the global element named as the root. Handle `sequence`, `choice`, `all`, complex type extension and restriction, `ref`, attribute groups and `xs:any` (shown as an opaque node). Stop recursion when a type repeats on the current branch and set `IsRecursive`.
2. **Sample XML.** Infer the structure from one or more samples. An element is repeating if it appears more than once under one parent in any sample. `MinOccurs` is 0 if any sample lacks it. Data types are inferred from all values: boolean, int, decimal, date, dateTime, otherwise string.
3. **XSD and samples together.** The XSD is authoritative for structure and types; samples add `SampleValues` only.
4. **Plain-language description (target only).** `ITargetSchemaDrafter` asks the AI for a draft target sample XML. The user reviews and edits it in the UI, then it is analyzed as a sample. The draft is saved under `samples/target/` like any other sample.

### Rules

- Read with `XmlReader` and secure settings (`DtdProcessing.Prohibit`, `XmlResolver = null`, `MaxCharactersInDocument` set from app settings, default 100 MB).
- Keep at most 5 distinct sample values per node, each cut to 80 characters.
- Report problems as diagnostics (ZS1xxx): an unresolved import, no root element found, inconsistent types across samples.

### Outline for the AI

`SchemaOutlineWriter` renders a compact, indented outline, one line per node. This is what the AI receives instead of documents:

```text
/Customer                          [1..1]
  @id            xs:int            [0..1]  e.g. 1042
  FirstName      xs:string         [1..1]  e.g. "John"
  LastName       xs:string         [1..1]  e.g. "Smith"
  Address                          [0..1]
    Street       xs:string         [1..1]  e.g. "123 Main Street"
    City         xs:string         [1..1]  e.g. "Greenville"
  Orders/Order                     [0..*]  repeating
    Total        xs:decimal        [1..1]  e.g. 19.99
```

“Share sample values with AI” is on by default. When the user turns it off for a project, sample values are left out.

## AI mapping analysis

The AI returns a draft Mapping Definition in which every rule is `suggested`. Code then checks each proposed path against the schema models, and the user approves or rejects each rule. Nothing the AI produces reaches the XSLT without an approved rule.

### Provider abstraction

- `MappingAnalyzer` depends only on `Microsoft.Extensions.AI.IChatClient`.
- Provider profiles live in app settings: `openai`, `azure-openai`, `anthropic`, `ollama`, each with a model name and endpoint. API keys come from environment variables or the OS credential store, never from project files.
- Register the client per profile in `ZoatStudio.Web` and `ZoatStudio.Cli`. Before adding provider packages, check what is current for each provider and confirm with the user.

### Prompt contract

Prompts are versioned embedded resources (`Prompts/mapping-analysis.v1.md`, `Prompts/target-draft.v1.md`). The prompt version is stored with each AI run in the project’s `.zoatstudio/ai-log/` folder.

**Input to the model:**

1. The source outline and the target outline (see XML and XSD analysis).
2. The output XSLT version and the list of allowed `func` names.
3. Rules the user has already approved, as fixed facts the model must not contradict.
4. Optional user hints (“Dates in the source are dd/MM/yyyy”).

**Output from the model:** JSON matching `schemas/ai-mapping-proposal.schema.json`, a subset of the Mapping Definition:

```json
{
  "rules": [ /* MappingRule tree, rooted at the target root; status and origin omitted */ ],
  "unmappedSource": [ { "path": "/Customer/@id", "reason": "No identifier in target" } ],
  "unmappedTarget": [ { "path": "/Person/Email", "reason": "No email in source" } ],
  "questions": [ "Is LastName always present?" ]
}
```

Use the provider’s structured-output (JSON Schema) mode where it exists. Otherwise ask for JSON only and parse the reply defensively.

### Post-processing

1. Parse the reply. If it is invalid, send one repair request quoting the parser error. If that also fails, return diagnostic ZS5001 and no rules.
2. Check every `target`, `context`, `forEach` and `path` against the models. Drop rules that refer to a path that does not exist and report ZS5010 with the path, so hallucinated fields never appear as mappings.
3. Check that `func` names are on the allowed list and that `xpath` expressions compile for the chosen XSLT version.
4. Clamp `confidence` to 0..1, set `origin = ai` and `status = suggested`.
5. Merge with the existing definition through `MappingMerger`: approved rules and all user rules are kept unchanged; previous AI suggestions are replaced; rejected rules stay rejected and are not proposed again.

### Behaviour in the UI

- Rules with confidence below 0.7 are highlighted for review. The threshold is a setting.
- Each rule shows its rationale. The model’s `questions` appear in a panel the user can answer and re-run with as hints.
- Large schemas (more than 400 nodes on either side) are analyzed per top-level target subtree, with the full source outline each time.

### Tests

Use a `FakeChatClient` that returns recorded replies from `tests/Fixtures/ai/*.json`. Cover: a valid reply, invalid JSON then a successful repair, a hallucinated path, an unknown function, and a merge that preserves approved rules.

## XSLT generation

`XsltGenerator` compiles a validated Mapping Definition into one XSLT file. It writes through `XmlWriter`, never string concatenation, so the output is always well-formed, and it is deterministic: same input, same bytes.

### Generation rules

1. Run `IMappingValidator` first. Any error stops generation and is returned as diagnostics.
2. Include `approved` rules only. Test runs in the UI may pass `IncludeSuggested = true`, which also generates `suggested` rules and adds warning ZS3005 for each. `rejected` rules are never generated.
3. Write `xsl:stylesheet` with the chosen version, every namespace from source and target, and `exclude-result-prefixes` for source prefixes.
4. Write `xsl:output` from `OutputOptions`, then one `xsl:param` per parameter.
5. Write a root template `match="/"` that applies templates to the root rule’s `context`.
6. Write one template per `container` and `repeat` rule, with `mode` set to the rule id. One mode per rule keeps templates unique, readable, and easy to override.
7. Inside a template, write attribute rules first (as `xsl:attribute`), then child rules in order.
8. `repeat` becomes `xsl:apply-templates select="{forEach}" mode="{id}"` with `xsl:sort` children for each sort key.
9. `emitWhen` wraps the node in `xsl:if test="..."`. When the source node is optional (`MinOccurs` 0) and the target is optional too, the generator adds that `xsl:if` itself. When the target is required and the source is optional, it emits the element anyway and adds warning ZS3010.
10. When `TraceComments` is on, write `<!-- rule {id} -->` before each rule’s output, and `<!-- rule {id} skipped: suggested -->` for rules left out.
11. If a rule has an override, write the override fragment in place of its template. The validator checks that the fragment is a single `xsl:template` with `mode` equal to the rule id.

### Output for the Customer to Person example

```xml
<?xml version="1.0" encoding="UTF-8"?>
<!-- Generated by Zoat Studio from customer-to-person.mapping.json. Edit the mapping or add an override instead of this file. -->
<xsl:stylesheet version="1.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform">
  <xsl:output method="xml" indent="yes" encoding="UTF-8"/>

  <xsl:template match="/">
    <xsl:apply-templates select="/Customer" mode="r-person"/>
  </xsl:template>

  <!-- rule r-person -->
  <xsl:template match="*" mode="r-person">
    <Person>
      <!-- rule r-fullname -->
      <FullName>
        <xsl:value-of select="concat(FirstName, ' ', LastName)"/>
      </FullName>
      <!-- rule r-location -->
      <xsl:if test="Address">
        <xsl:apply-templates select="Address" mode="r-location"/>
      </xsl:if>
    </Person>
  </xsl:template>

  <xsl:template match="*" mode="r-location">
    <Location>
      <!-- rule r-street -->
      <StreetAddress><xsl:value-of select="Street"/></StreetAddress>
      <!-- rule r-city skipped: suggested -->
    </Location>
  </xsl:template>
</xsl:stylesheet>
```

### Differences between XSLT versions

Each expression kind and built-in function has an emitter for 1.0 and one for 2.0 in `Generator/Functions/`. When a feature cannot be expressed in the chosen version, the validator reports ZS2020 before generation runs.

| Feature | XSLT 1.0 output | XSLT 2.0 output |
| --- | --- | --- |
| `concat` with `skipEmpty` | `xsl:if` per part, separators added between non-empty parts | `string-join((a, b)[normalize-space(.)], ' ')` |
| `upper`, `lower` | `translate()` with A–Z and a–z | `upper-case()`, `lower-case()` |
| `replace` | Literal text only, through a recursive named template | `replace()` with regex |
| `formatDate` | Supported for ISO input with fixed patterns (`yyyy-MM-dd`, `dd/MM/yyyy`, `MM/dd/yyyy`) through `substring` | `format-date()` / `format-dateTime()` |
| `formatNumber`, `round` | `format-number()`, `round()` | Same |
| `lookup` | `xsl:choose` over the table entries | A variable holding the table, read with `key()` |
| `default` | `xsl:choose` on `normalize-space()` | `(path[normalize-space(.)], 'default')[1]` |

Emit helper named templates (for example the recursive replace) only when a rule uses them, and only once per stylesheet.

## Transformation engines and validation

XSLT runs behind `IXsltEngine`, and the engine is chosen by the definition’s XSLT version. A five-stage validation pipeline reports every problem as a diagnostic tied to a rule, a file line or a target path.

### Engines

| Engine | Project | Versions | Notes |
| --- | --- | --- | --- |
| `XslCompiledTransform` | `ZoatStudio.Engines` | 1.0 | Built in. `XsltSettings.Default` (no `document()`, no script), `XmlResolver = null` |
| XmlZoat | `ZoatStudio.Engines.XmlZoat` | 2.0 (1.0 through its `XslCompiledTransform`-compatible facade) | Stephen’s library (github.com/sfager/xmlzoat). Referenced as a NuGet package from a local package source |
| Saxon | not planned | 2.0, 3.0 | Not added. XSLT 3.0 support is planned in XmlZoat |

`EngineRegistry` returns the engines that support a version, and the project settings pick the default for each version. Until the XmlZoat adapter exists there is no 2.0 emitter, so generating a 2.0 definition returns diagnostic ZS3002 and no XSLT; `EngineRegistry` returns ZS4001 (“no engine available for XSLT 2.0”) if a 2.0 stylesheet is run anyway.

Each engine returns:

- `CompileResult`: success flag, compiled handle, and diagnostics with line and column.
- `TransformResult`: output text, `xsl:message` output, duration, and runtime diagnostics.

Every transform runs with a timeout (default 30 seconds, in settings) through the `CancellationToken`, so a runaway stylesheet cannot lock the app.

### Validation pipeline

1. **Mapping validation** (ZS2xxx): every path exists in the models; required target nodes have an approved rule or are listed in `unmapped`; rule ids are unique; functions and expressions are valid for the XSLT version; override fragments have the right shape.
2. **Compile** (ZS3xxx, ZS4xxx): compile the generated XSLT and map engine errors back to rules through the rule-to-line map.
3. **Run**: transform each source sample listed in the project’s test cases.
4. **Schema check**: if the target has an XSD, validate the output with `XmlSchemaSet` and collect every validation event, not just the first.
5. **Expected output**: if the test case has an expected file, compare with an XML-aware diff that ignores insignificant whitespace, attribute order and namespace prefix choice, and reports differences by path.

`TestRunner` in `ZoatStudio.Engines` runs stages 2 to 5 for all test cases. The CLI command `zoatstudio test <project>` and the UI’s Test workspace both use it, and the CLI exits with a non-zero code when any test case fails.

## Blazor UI workspaces

The UI is a thin layer over the services above: components call services and render results, with no mapping logic of their own. The layout follows an IDE: a project explorer on the left, workspace tabs in the centre, and a diagnostics panel along the bottom.

### Shell

- **Project explorer**: schemas, samples, mappings, test cases and generated XSLT for the open project. Double-click opens the matching workspace.
- **Diagnostics panel**: every diagnostic from the last action, sortable by severity. Clicking one selects its rule, or opens the file at its line.
- **Command bar**: Open project, New project, Analyze with AI, Generate, Run tests, Save.

### Workspace 1: Documents

- Side-by-side source and target panels. Each holds an XSD, one or more samples, or (target only) a plain-language description box with a “Draft target” button.
- Below each, the resulting `SchemaModel` tree with type, cardinality and sample values.
- An “Analyze with AI” button, with a checkbox for sharing sample values.

### Workspace 2: Mapping

- Three columns: source tree, rule tree (mirroring the target), and a rule inspector.
- Drag a source node onto a target node to create an `element` rule with a `path` value. Drag a repeating source node onto a repeating target node to create a `repeat` rule.
- The inspector edits the selected rule: node type, value expression (a form per kind: direct, concat, constant, parameter, function, lookup, conditional, raw XPath), `context`, `forEach`, sort keys, `emitWhen`, notes.
- Each rule shows a status badge and AI confidence. Approve and Reject buttons, plus “Approve all above 0.9”.
- Filters: unmapped target nodes, suggested rules, rules with diagnostics.
- Selecting a rule highlights its source nodes. Drawn connector lines between trees can come after v1.
- Every edit runs mapping validation in the background (debounced 300 ms) and refreshes the diagnostics panel.

### Workspace 3: XSLT

- Monaco shows the generated XSLT read-only, with diagnostics as editor markers.
- “Override this template” on any rule’s template copies it into an editable override held in the definition. Overridden templates are marked in both the rule tree and the editor.
- “Remove override” returns the rule to generated output.
- “Eject to XSLT” (with a confirmation dialog) saves the XSLT as a hand-maintained file and marks the mapping as ejected; the mapping is no longer regenerated.

### Workspace 4: Test

- A list of test cases (source sample, optional expected output).
- Run one or all. Results show the output in Monaco, a side-by-side diff with the expected output, schema validation errors, and `xsl:message` output.
- A “Include suggested rules” toggle for preview runs.

### UI implementation notes

- Each workspace has a state service (scoped per circuit) that owns the open project and raises change events; components subscribe.
- Long operations (AI analysis, test runs) show progress and a Cancel button that cancels the token.
- Use `BlazorMonaco` for editors and MudBlazor `MudTreeView` for trees. Large trees (over 1,000 nodes) load children lazily.

## Project files and persistence

A project is a plain folder of text files that can be committed to Git. In v1 nothing is stored in a database: JSON on disk is the source of truth.

```text
CustomerIntegration/
├── CustomerIntegration.zoatstudio.json     # project manifest
├── schemas/
│   └── customer.xsd
├── samples/
│   ├── source/customer-1.xml
│   └── target/person.xml
├── mappings/
│   └── customer-to-person.mapping.json
├── tests/
│   └── customer-to-person/
│       ├── case-01.input.xml
│       └── case-01.expected.xml
├── generated/
│   └── customer-to-person.xslt          # rewritten on every Generate
└── .zoatstudio/                          # local cache and AI logs; add to .gitignore
```

### Manifest

```json
{
  "formatVersion": "1.0",
  "name": "Customer integration",
  "mappings": ["mappings/customer-to-person.mapping.json"],
  "engines": { "1.0": "xslcompiledtransform", "2.0": "xmlzoat" },
  "ai": { "profile": "default", "shareSampleValues": true }
}
```

### Rules

- All paths in project files are relative to the project folder and use `/`.
- Write files atomically: write to a temporary file in the same folder, then replace.
- JSON is written with 2-space indentation and stable member order, so diffs stay small.
- Each format has a `formatVersion`. `ProjectStore` upgrades older versions on load through ordered migration steps and never writes an older version.
- App-level settings (AI provider profiles, recent projects, timeouts, confidence threshold) live in `settings.json` under the user’s application data folder, never in a project.
- API keys are read from environment variables (`ZOATSTUDIO_OPENAI_KEY` and similar) or the OS credential store, never written to any file.

## Milestones

There are seven milestones, built in order. The deterministic core (schema analysis, Mapping Definition, generator, engine) is finished and tested from the command line before the AI and the mapping UI are added, so each later step has a working base to test against. At the end of each milestone, Claude Code runs `dotnet build` and `dotnet test`, updates `CLAUDE.md` with the current state, and stops for review.

### M0: Scaffolding

- [ ] Create the solution, projects and test projects as in Solution structure, with `global.json`, `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig` and `.gitignore`.
- [ ] Add `CLAUDE.md` and `docs/IMPLEMENTATION_GUIDE.md`.
- [ ] Add the architecture test for `ZoatStudio.Core` dependencies.
- [ ] Add a CI workflow (GitHub Actions) that builds and tests on Windows, macOS and Linux, and an MIT LICENSE file, in the github.com/sfager/ZoatStudio repository.

*Done when:* the empty solution builds with warnings as errors, and CI passes on all three platforms.

### M1: Schema analysis

- [ ] `SchemaModel` types and `Diagnostic` types in Core.
- [ ] `XsdSchemaReader`, `SampleSchemaInferrer`, `SchemaModelMerger`, `SchemaOutlineWriter`.
- [ ] CLI: `zoatstudio analyze <file.xsd|file.xml>...` prints the outline.
- [ ] Web: a Documents page that loads files and shows the two trees (no project handling yet).

*Done when:* the fixtures for nested elements, attributes, repeating elements, `xs:choice`, namespaces, type extension and a recursive type all produce the expected outline (golden files), and an XML file with a DTD is rejected safely.

### M2: Mapping Definition, generator and XSLT 1.0 engine

- [ ] Mapping models, `mapping-definition.schema.json`, `MappingSerializer` with schema validation.
- [ ] `MappingValidator` for the ZS2xxx checks.
- [ ] `XsltGenerator` with the 1.0 emitter and the built-in function library.
- [ ] `XslCompiledTransformEngine`, `EngineRegistry`, `TestRunner` with XSD validation and XML-aware diff.
- [ ] `ProjectStore` with the project folder layout. Test cases are found by convention under `tests/<mapping id>/`.
- [ ] CLI: `zoatstudio generate <project>` and `zoatstudio test <project>`.

*Done when:* every fixture scenario has a hand-written Mapping Definition that generates XSLT matching its golden file, runs, and produces the expected output; generating twice gives identical bytes.

### M3: AI mapping analysis

- [ ] Prompt resources and `ai-mapping-proposal.schema.json`.
- [ ] `MappingAnalyzer` with repair, path checks and `MappingMerger`.
- [ ] `TargetSchemaDrafter` for plain-language target descriptions.
- [ ] Provider profile configuration for OpenAI and Ollama first.
- [ ] CLI: `zoatstudio analyze --map <project> <mapping>` writes suggested rules into the definition.

*Done when:* the recorded-reply tests pass, hallucinated paths are dropped with ZS5010, approved rules survive a re-run unchanged, and a manual run against a live model on the Customer to Person fixture produces a definition that passes validation.

### M4: Mapping workspace

- [ ] Project open/new/save in the Web app, project explorer, diagnostics panel.
- [ ] Mapping workspace: trees, drag and drop, rule inspector for every value kind, approve and reject, filters.
- [ ] Background validation on edit.

*Done when:* a user can build the Customer to Person mapping from empty without editing JSON, and bUnit tests cover the inspector forms and the approve/reject flow.

### M5: XSLT and Test workspaces

- [ ] Monaco XSLT view with diagnostics markers and rule-to-line navigation.
- [ ] Overrides: create, edit, validate, remove; eject to XSLT.
- [ ] Test workspace with output view, diff and schema errors; suggested-rules preview toggle.

*Done when:* an override survives an AI re-run and a regeneration, an engine error in an override points to the right rule, and all fixture test cases can be run from the UI.

### M6: XSLT 2.0, more providers, packaging

- [ ] `ZoatStudio.Engines.XmlZoat` adapter and the 2.0 emitter; run the integration fixtures under both versions.
- [ ] Azure OpenAI and Anthropic provider profiles.
- [ ] Self-contained `dotnet publish` for win-x64, osx-arm64 and linux-x64 that starts the server and opens the browser.
- [ ] ADR recording the desktop shell: a .NET MAUI Blazor Hybrid app hosting the shared Razor components (see Decisions).

*Done when:* the 2.0 fixtures pass on XmlZoat, and the published app starts on all three platforms with no .NET SDK installed.

## Testing strategy

Tests are built around shared fixture scenarios. Each scenario is one folder that every test layer reuses, from the schema analyzer through to the full integration run.

### Fixture scenario layout

```text
tests/Fixtures/scenarios/<name>/
├── source.xsd            (optional)
├── source.xml
├── target.xsd            (optional)
├── target.xml
├── source.outline.txt    golden outline
├── mapping.json          hand-written definition
├── expected.v1.xslt      golden XSLT 1.0
├── expected.v2.xslt      golden XSLT 2.0 (from M6)
└── expected-output.xml
```

### Scenarios

| Scenario | What it proves |
| --- | --- |
| `flat-rename` | Direct element-to-element mapping with new names |
| `concat-split` | Concat with separator and `skipEmpty` |
| `nested-restructure` | Containers with a changed `context` (Customer to Person) |
| `repeating-collection` | `repeat` with sort keys |
| `attributes-elements` | Attribute to element and element to attribute |
| `namespaces` | Different namespaces and prefixes on each side |
| `optional-required` | Generated `xsl:if` for optional nodes, warning ZS3010 |
| `conditional-values` | `choose` and `emitWhen` |
| `lookup-codes` | Lookup tables with a default |
| `date-number-format` | `formatDate`, `formatNumber` in each version |
| `override` | A user override surviving regeneration |

### Test layers

1. **Unit tests** per project, NUnit with Arrange / Act / Assert.
2. **Golden-file tests** for the outline writer and the generator. When a golden file differs, the test writes `*.actual` next to it; set the `ZOATSTUDIO_UPDATE_GOLDEN=1` environment variable to accept changes on purpose.
3. **Integration tests**: for every scenario, definition to XSLT to run to schema check to compare with expected output.
4. **AI tests** with `FakeChatClient` and recorded replies only.
5. **Component tests** with bUnit for the inspector, trees and approve/reject flow.
6. **Security tests**: an XML file with an external entity, a DTD, and an XSLT using `document()` are all rejected or neutralised.

Every generated XSLT in the test suite must also compile in `XslCompiledTransform` (1.0) or XmlZoat (2.0). A dedicated test asserts this for every scenario.

## Decisions

Stephen settled these on 2026-12-19. Claude Code records each in an ADR at the milestone named and follows it from then on.

| Decision | Outcome | Applies from |
| --- | --- | --- |
| Name, licence and repository | Product renamed **Zoat Studio**; MIT licence; repository [github.com/sfager/ZoatStudio](https://github.com/sfager/ZoatStudio) | M0 |
| AI provider and sample values | Ollama locally is the default provider; sample values are shared with the AI by default | M3 |
| Persistence | JSON files only; SQLite is not needed | M4 |
| Default XSLT output version | XSLT 2.0 once the XmlZoat adapter is integrated; 1.0 until then | M6 |
| XmlZoat reference | The local XmlZoat NuGet package, from a local package source | M6 |
| Desktop shell | .NET MAUI Blazor Hybrid app hosting the same Razor components | After M6 |
| XSLT 3.0 | No Saxon engine; XSLT 3.0 support is planned in XmlZoat | After v1 |
