# SPEC-003 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for asset/component endpoints | WPF agent -> backend owner | GitHub issue | none | n/a | Filed; asset routes published in candidate `383d2df` (unreviewed) |
| T002 Models, port and demo adapter on the published shapes | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Assets/` | T001 published | Core.Tests (mock) | Done |
| T003 View models + `AssetRepairModule.Create(demo, session, http)` | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Assets/` | T002 | Core.Tests (mock) | Done |
| T004 Views per D-T5 mapping | WPF agent | `apps/desktop/Goldtech.Desktop/Views/Assets/` | T003 | Linux build (XAML compiles); Windows UI unverified | Done, not run on Windows |
| T004b Shell wiring (composition, `IModuleReset` on sign-out, template merge) | Lead | `WorkbenchServices.cs`, `ShellViewModel.cs`, `MainWindow.xaml`, `ModuleCapabilityTests.cs` | T003, T004 | Core.Tests, smoke | Pending lead |
| T006 HTTP adapter + contract-checked tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core/Assets/`, `Core.Tests/HttpAssetRepairApiTests.cs` | T001 published | stub + pinned OpenAPI | Done |
| T005 Real-backend integration tests | WPF agent | `apps/desktop/Goldtech.Desktop.Core.Tests/AssetRepairIntegrationTests.cs`, `AssetSetup.cs` | T001 | opt-in env (composed backend) | Done against candidate `383d2df` |
| T007 Technical report view (FR-009) | WPF agent | later work package | `GET /assets/{id}/technical-report` | n/a | Not started |
