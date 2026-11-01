# Goldtech Technical Service Workbench (WPF)

Technician workspace for Goldtech ITSM · ITAM · RMA. Spec: `specs/002-wpf-technician-workbench/` (Draft, unreviewed).

## Status

PR 1 slice: shell, **Technician Work Queue**, **Ticket Diagnosis & Resolution** (reported problem / findings / verified diagnosis / work log / resolution / history).
Not yet: asset & repair workspace, RMA technical assessment, AI-assisted documentation, printing, authentication.

**All data is an in-memory MOCK (`FakeTicketApi`)**; the API publishes no ticket contract yet (`docs/contract-requests.md`). No end-to-end backend integration has been demonstrated.

## Layout

| Project | Target | Purpose |
|---|---|---|
| `Goldtech.Desktop.Core` | `net10.0` | Models, `ITicketApi` port, mock API, view models (no WPF; builds/tests on Linux) |
| `Goldtech.Desktop.Core.Tests` | `net10.0` | xUnit view-model tests (mocked, `Kind=Mock`) |
| `Goldtech.Desktop` | `net10.0-windows` | WPF-UI Fluent shell, views, DI composition |

## Commands

```
dotnet test Goldtech.Desktop.Core.Tests                                  # any OS
EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx           # Linux: XAML/compile check only
dotnet build Goldtech.Desktop.slnx -c Release                            # Windows: real build
```

Root `global.json` pins SDK `10.0.100` with `rollForward: latestPatch`; newer feature bands fail. Local runs used an untracked `apps/desktop/global.json` with `latestFeature` (do not commit). See contract requests.

## Verification layers

1. Source/unit: Core tests + format on any host (see `docs/evidence.md`).
2. Native Windows build: `windows` job in `.github/workflows/dotnet.yml`. A Linux cross-target build is **not** a Windows test.
3. Native Windows runtime/UI smoke: **not performed** (no Windows environment available). Wine is not proof of WPF support.
