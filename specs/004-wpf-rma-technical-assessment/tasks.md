# SPEC-004 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for RMA endpoints and lifecycle | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Models and ports (customer product types) | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/` | T001 (proposed shape) | Core.Tests | Done against PROPOSED port; reconcile when issue #9 is published |
| T003 View models + demo fixtures | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/` | T002 | Core.Tests (`Rma*Tests`) | Done (mock tests) |
| T004 Views per D-T4 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/Rma/` | T003 | Windows CI build, smoke | Built on Linux (EnableWindowsTargeting); Windows UI unverified; shell wiring by lead |
| T005 Printable technical report (blank signature fields) | WPF agent | `Core/Rma/ServiceReportBuilder.cs`, `Views/Rma/` | T003 | Core.Tests + Windows print layout review | Builder tested; print layout review pending |
| T006 HTTP adapter + real-backend tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/` | issue #9 published | Core.Tests, integration | Blocked |
