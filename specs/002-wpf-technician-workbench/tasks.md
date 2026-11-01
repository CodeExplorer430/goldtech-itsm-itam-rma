# SPEC-002 — Exclusive task ownership

| Task | Human/agent owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Spec + contract request | WPF agent | `specs/002-*`, `apps/desktop/docs/` | none | n/a | In progress |
| T002 Core models, HTTP adapter, session | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | T001, PR #1 contract | Core.Tests (mock + real backend) | Done (pending review) |
| T003 Queue, workspace, login view models | WPF agent | `apps/desktop/Goldtech.Desktop.Core/ViewModels/` | T002 | Core.Tests | Done (pending review) |
| T004 WPF shell + Stitch-mapped views | WPF agent | `apps/desktop/Goldtech.Desktop/`, `apps/desktop/docs/design-mapping.md` | T003 | Windows CI build; Windows UI smoke OUTSTANDING | Implemented, not UI-tested |
| T005 CI Windows job (root workflow; needs owner approval) | human owner | `.github/workflows/dotnet.yml` | T004 | CI | Proposed |
| T006 Smoke harness + Wine experiment | WPF agent | `apps/desktop/Goldtech.Desktop.SmokeTests/`, `apps/desktop/tools/`, `apps/desktop/docs/wine-experiment.md` | T004 | Wine run 3 PASS (experimental) | Done |
| T007 Windows CI: Core tests + smoke host (root workflow) | CI owner | `.github/workflows/dotnet.yml` | T006 | CI | Proposed in `apps/desktop/docs/ci-proposal.md` |
