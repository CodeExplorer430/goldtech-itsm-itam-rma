# SPEC-005 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for the draft endpoint | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Port, models, fact-hint helper | WPF agent | `apps/desktop/Goldtech.Desktop.Core/AiDraft/` | T001 published | Core.Tests | Done against the PROPOSED shape + demo adapter; HTTP adapter blocked on issue #10 |
| T003 Editor view-model state machine | WPF agent | `apps/desktop/Goldtech.Desktop.Core/AiDraft/` | T002 | Core.Tests | Done (Mock tests) |
| T004 Dual-pane view per D-T3 / D-T3-ERR | WPF agent | `apps/desktop/Goldtech.Desktop/Views/AiDraft/` | T003 | Windows CI build, smoke | Written; Linux cross-target compile only, `NATIVE_WINDOWS_UI_UNVERIFIED` |
| T005 Integration with work-log save | Lead (workspace/composition owner) | workspace, composition, templates | SPEC-002 workspace | Core.Tests, real backend | Open: accept delegate shape proven against the demo work-log command; workspace/composition wiring not done |
