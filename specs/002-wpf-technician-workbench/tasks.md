# SPEC-002 — Exclusive task ownership

| Task | Human/agent owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Spec + contract request | WPF agent | `specs/002-*`, `apps/desktop/docs/` | none | n/a | In progress |
| T002 Core models, ports, errors | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | T001 | Core.Tests | Not started |
| T003 Queue + detail view models | WPF agent | `apps/desktop/Goldtech.Desktop.Core/ViewModels/` | T002 | Core.Tests | Not started |
| T004 WPF shell + views | WPF agent | `apps/desktop/Goldtech.Desktop/` | T003 | Windows CI build | Not started |
| T005 CI Windows job (root workflow; needs owner approval) | human owner | `.github/workflows/dotnet.yml` | T004 | CI | Proposed |
