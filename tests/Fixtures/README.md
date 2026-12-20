# Test fixtures

Shared scenarios live in `scenarios/<name>/`, one folder per scenario, reused by every test layer.
See "Testing strategy" in `docs/IMPLEMENTATION_GUIDE.md` for the folder layout and the scenario list.
Recorded AI replies for `FakeChatClient` live in `ai/` (from M3).

Schema-only cases (`xs:choice`, type extension, recursion, facets) live in `schemas/<name>/`, and inputs that must be refused
(DTD, external entity) in `security/`. They are not scenarios; see `docs/decisions/0004-fixture-layout-for-schema-cases.md`.
