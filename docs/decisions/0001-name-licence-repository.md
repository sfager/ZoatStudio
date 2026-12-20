# 0001: Product name, licence and repository

- Status: accepted
- Date: 2026-12-19
- Milestone: M0

## Context

The product was planned as XmlMapper. Stephen settled the name, licence and home before scaffolding.

## Decision

- The product is **Zoat Studio**. The solution, projects and namespaces are `ZoatStudio.*`, the CLI is `zoatstudio`,
  the project manifest is `*.zoatstudio.json`, the local project folder is `.zoatstudio/`, and environment variables
  start with `ZOATSTUDIO_`. Diagnostic codes use the `ZS` prefix (`ZS1xxx` to `ZS5xxx`).
- The licence is MIT.
- The repository is https://github.com/sfager/ZoatStudio.

## Consequences

Every new project, namespace, command and setting uses these names.
