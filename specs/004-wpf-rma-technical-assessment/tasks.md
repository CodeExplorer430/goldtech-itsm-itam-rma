# SPEC-004 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for RMA endpoints and lifecycle | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Models and ports (customer product types) | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | T001 published | Core.Tests | Blocked |
| T003 View models | WPF agent | `apps/desktop/Goldtech.Desktop.Core/ViewModels/` | T002 | Core.Tests | Blocked |
| T004 Views per D-T4 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/` | T003 | Windows CI build, smoke | Blocked |
| T005 Printable technical report (blank signature fields) | WPF agent | `apps/desktop/Goldtech.Desktop/` | T003 | Windows print layout review | Blocked |
