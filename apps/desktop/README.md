# Goldtech Technical Service Workbench (WPF)

Technician workspace for Goldtech ITSM · ITAM · RMA. Spec: `specs/002-wpf-technician-workbench/` (Draft, unreviewed).

## Status

Slice: shell, native sign-in, **Technician Work Queue**, **Ticket Workspace** (reported problem / findings / verified diagnosis with evidence / work log / resolution / audit history) against the reviewed `/api/v1` ticket contract (backend PR #1, unmerged, pending human security review).
Not yet: asset and repair workspace, RMA assessment, AI-assisted documentation, printing, dark theme, `NavigationView`.
Composition root (real HTTP adapters by default, demo only with `--demo`): `Goldtech.Desktop.Core/Composition/WorkbenchServices.cs`.
Specs: `specs/002-wpf-technician-workbench/` (Draft). Design mapping and gap report: `docs/design-mapping.md`. Evidence: `docs/evidence.md`. Open API requests: `docs/contract-requests.md`.

## Run

- Real API: set `GOLDTECH_API_BASE`, or put `goldtech.settings.json` containing `{ "apiBaseUrl": "https://..." }` beside the executable (the variable wins; a wrong file stops the app). The address is a server only (no path, query, fragment or credentials); HTTPS, plain HTTP only for localhost; default `https://localhost:7443/`, start the app, sign in with an operator-provisioned Technician account. The session token lives in memory only.
- Approved servers: either setting may only name this computer (loopback) or an origin built into the app with `-p:GoldtechApprovedApiOrigins=https://api.example.test` (several joined with `%3B`; empty by default). Anything else stops the app with a configuration message. `tools/package-windows.py --approved-origins` (same list, `;` separated) checks it against the assembly and records it in `provenance.json`.
- Demo preview: `Goldtech.Desktop.exe --demo` uses a synthetic in-memory adapter with a visible DEMO banner (account `technician.demo`, any password). Not integration evidence.

## Layout

| Project | Target | Purpose |
|---|---|---|
| `Goldtech.Desktop.Core` | `net10.0` | Models, ports, `HttpTicketApi`/`HttpAuthApi`, session, view models, demo adapter (no WPF; builds and tests on Linux) |
| `Goldtech.Desktop.Core.Tests` | `net10.0` | xUnit: mocked view-model/adapter tests (`Kind=Mock`) and opt-in real-backend tests (`Kind=Integration`) |
| `Goldtech.Desktop` | `net10.0-windows` | WPF-UI shell, views, design tokens |
| `Goldtech.Desktop.SmokeTests` | `net10.0-windows` | Automated runtime smoke host (same app assembly; not shipped); used by `tools/wine-smoke.sh` and proposed for Windows CI |

## Commands

```
dotnet test Goldtech.Desktop.Core.Tests                                  # any OS; integration tests skip without env
EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx           # Linux: compile/XAML check only
dotnet build Goldtech.Desktop.slnx -c Release                            # Windows: real build
# Real backend (synthetic accounts it-requester / it-supervisor / it-technician; cert is pinned, not trusted globally):
GOLDTECH_API_URL=https://localhost:17443/ GOLDTECH_IT_PASSWORD=... GOLDTECH_IT_TLS_CERT=cert.pem \
  dotnet test Goldtech.Desktop.Core.Tests --filter "Kind=Integration"
```

## Wine experiment (optional, experimental)

`tools/wine-smoke.sh` publishes win-x64 self-contained builds, creates a fresh Wine prefix under the git-ignored `TestResults/wine/`, runs the real app and the smoke harness, and removes only its own prefix. Details and limits: `docs/wine-experiment.md`. A Wine pass is **not** Windows validation.

## Verification layers

1. Source/unit: Core tests, format, vulnerable-package scan on any host (see `docs/evidence.md`).
2. Native Windows build: `windows` job in `.github/workflows/dotnet.yml`. A Linux cross-target build is **not** a Windows test.
3. Native Windows runtime/UI smoke: **not performed** (`NATIVE_WINDOWS_UI_UNVERIFIED`). Wine is not proof of WPF support; see `docs/wine-experiment.md` and `docs/ci-proposal.md`.
