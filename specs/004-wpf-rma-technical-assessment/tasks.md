# SPEC-004 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for RMA endpoints and lifecycle | WPF agent -> backend owner | GitHub issue | none | n/a | Answered by the published product-service contract (candidate 383d2df, unmerged) |
| T002 Models and port | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/` | T001 | Core.Tests | Done: contract-shaped models, 7-method port |
| T003 View models + demo fixtures | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/` | T002 | Core.Tests (`Rma*Tests`) | Done (mock tests) |
| T004 Views per D-T4 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/Rma/` | T003 | Windows CI build, smoke | Reworked for the 1000 px minimum width; built on Linux (EnableWindowsTargeting); Windows UI unverified; shell wiring by lead |
| T005 Printable technical report (blank signature fields) | WPF agent | `Core/Rma/ServiceReportBuilder.cs`, `Views/Rma/` | T003 | Core.Tests + Windows print layout review | Built from server report data; builder tested; print layout review pending |
| T006 HTTP adapter + real-backend tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Rma/`, Core.Tests | T001 | `HttpRmaAssessmentApiTests`, `RmaIntegrationTests` | Done against the composed candidate (Linux) |
| T007 Text codec (rows, diagnosis, recommendation, actions) | WPF agent | `Core/Rma/AssessmentTextCodec.cs` | T002 | `AssessmentTextCodecTests` | Done |
