# SPEC-003 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for asset/repair/component endpoints | WPF agent -> backend owner | GitHub issue | none | n/a | Filed |
| T002 Models and port (PROPOSED shapes) + demo adapter | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Assets/` | T001 (proposed only) | Core.Tests (mock) | Done against proposal; rework when published |
| T003 View models + `AssetRepairModule.Create(demo)` | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Assets/` | T002 | Core.Tests (mock) | Done (demo only) |
| T004 Views per D-T5 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/Assets/` | T003 | Linux build (XAML compiles); Windows UI unverified | Done, not run on Windows |
| T004b Shell wiring (composition + template merge) | Lead | `WorkbenchServices.cs`, `MainWindow.xaml`, `ModuleCapabilityTests.cs` | T003, T004 | Core.Tests, smoke | Pending lead |
| T006 HTTP adapter + OpenAPI drift test | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Api/` | T001 published | stub + real backend | Blocked on issue #8 |
| T005 Real-backend integration tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core.Tests/` | T001 | opt-in env | Blocked |
