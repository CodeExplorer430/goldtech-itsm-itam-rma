# SPEC-003 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for asset/repair/component endpoints | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Models and ports | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | T001 published in OpenAPI | Core.Tests | Blocked |
| T003 View models | WPF agent | `apps/desktop/Goldtech.Desktop.Core/ViewModels/` | T002 | Core.Tests | Blocked |
| T004 Views per D-T5 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/` | T003 | Windows CI build, smoke | Blocked |
| T005 Real-backend integration tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core.Tests/` | T001 | opt-in env | Blocked |
