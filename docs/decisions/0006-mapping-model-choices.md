# 0006: Mapping model and generator choices made in M2

- Status: accepted (items 1, 8 and 10 were confirmed by Stephen on 2026-12-20; the guide is amended to match)
- Date: 2026-12-20
- Milestone: M2

## Context

The guide fixes the shape of the Mapping Definition. Building the generator exposed places where it is silent or where its
examples and its text disagree.

## Decision

1. **`status` and `origin` are optional on rules** and default to `approved` and `user`. The guide's own example omits them
   on container rules. They are written back explicitly by the serializer, so files stay canonical. This is a relaxation, not
   a format change: every document that was valid before is still valid.
2. **`$schema` is dropped on load.** It has no record member; `Serialize(definition, schemaPath)` writes it back.
3. **Definitions use explicit prefixes only** (ZS2018). A default namespace in the namespaces map is refused, because XPath 1.0
   cannot address it.
4. **A lookup with no default gives empty text** when the key is missing. A table's `default`, when present, wins.
5. **`IXsltGenerator.Generate` takes the source and target `SchemaModel`s** as well as the definition and options, because the
   validator checks paths against them and the generator uses them to decide when an `xsl:if` is needed (ZS3010). The
   generator takes an `IMappingValidator` and refuses to emit when validation has errors.
6. **The pipeline (open project, analyse, validate, generate, compile, test) lives in the CLI**, not in Engines, because
   `ZoatStudio.Engines` may reference only Core. Web will reuse it from M4 by moving it to a shared project then if needed.
7. **`SecureXml`, `FolderRestrictedResolver` and `XsltFragment` moved to `ZoatStudio.Core.Xml`**, and `SchemaPathResolver` to
   `ZoatStudio.Core.Schema`, so Schema, Mapping, Generator and Engines share one secure reader.
8. **The XSLT 2.0 emitter is deferred to M6** with the XmlZoat adapter. Until then a 2.0 definition returns ZS3002 and no XSLT.
   The guide's earlier wording (an XSLT file plus ZS4001) was replaced: writing a 2.0 file nothing can run adds nothing.
9. **Function semantics in 1.0:** `trim` is `normalize-space` (it also collapses inner runs of whitespace), and
   `upper`/`lower` use `translate` over the ASCII letters only. Both are documented limits of 1.0, and part of the
   reason XSLT 2.0 becomes the default once available.
10. **A repeat rule may carry a value**, used for repeating simple elements such as `Author`. It is written as the item's text.
    The guide now allows `value` on a `repeat` rule without children. Without it a repeating simple element (a list of
    `Author` strings) cannot be mapped at all. Existing documents keep their meaning, so `formatVersion` stays `1.0`.

## Consequences

- Rules read as short files; the format stays compatible with the guide.
- Non-ASCII text is not case-converted in 1.0 output.
- Moving the pipeline out of the CLI later is a mechanical change.
