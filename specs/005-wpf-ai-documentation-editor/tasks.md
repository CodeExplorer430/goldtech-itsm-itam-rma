# SPEC-005 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for the draft endpoint | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Port, models, fact-hint helper | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | T001 published | Core.Tests | Blocked |
| T003 Editor view-model state machine | WPF agent | `apps/desktop/Goldtech.Desktop.Core/ViewModels/` | T002 | Core.Tests | Blocked |
| T004 Dual-pane view per D-T3 / D-T3-ERR | WPF agent | `apps/desktop/Goldtech.Desktop/Views/` | T003 | Windows CI build, smoke | Blocked |
| T005 Integration with work-log save | WPF agent | `apps/desktop/Goldtech.Desktop.Core/` | SPEC-002 workspace | Core.Tests, real backend | Blocked |
