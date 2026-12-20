# 0002: Decisions settled before implementation

- Status: accepted
- Date: 2026-12-19
- Milestone: M0 (each item applies from the milestone shown)

## Context

The implementation guide listed open questions. Stephen answered them on 2026-12-19.

## Decision

| Decision | Outcome | Applies from |
| --- | --- | --- |
| AI provider and sample values | Ollama locally is the default provider; sample values are shared with the AI by default | M3 |
| Persistence | JSON files only; SQLite is not needed | M4 |
| Default XSLT output version | XSLT 2.0 once the XmlZoat adapter is integrated; 1.0 until then | M6 |
| XmlZoat reference | The local XmlZoat NuGet package, from a local package source | M6 |
| Desktop shell | .NET MAUI Blazor Hybrid app hosting the same Razor components | After M6 |
| XSLT 3.0 | No Saxon engine; XSLT 3.0 support is planned in XmlZoat | After v1 |

## Consequences

- Keep UI components movable into a Razor class library so the MAUI shell can share them.
- No database packages are added.
- Write a dedicated ADR when each item is implemented at its milestone.
