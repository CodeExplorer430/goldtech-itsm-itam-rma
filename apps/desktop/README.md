# Goldtech Technical Service Workbench (WPF)

Technician workspace for Goldtech ITSM · ITAM · RMA. Specs: `specs/002-wpf-technician-workbench/`, `specs/003-internal-asset-repair/`, `specs/004-rma-technical-assessment/`, `specs/005-ai-documentation-assistance/`.

## Status

Implemented against the reviewed `/api/v1` contract (`docs/api/openapi-v1.json`):
- **Shell & sign-in**: native WPF-UI shell, Light / Dark / High-Contrast theme switching (`ThemeService`), in-memory Bearer token session with expiry recovery and safe logout, and Web Portal manual-intake shortcut (`Record request (Web)` -> `{portalOrigin}/manual-intake`, validated HTTPS / loopback only; no duplicate WPF intake form per `ADR-0002`).
- **Assigned & Unassigned Jobs (`QueuePage`)**: technician/supervisor job queue with filter/pagination plus minimized `Unassigned` queue (`GET /api/v1/tickets/unassigned`) and controlled technician self-assignment (`POST /api/v1/tickets/{id}/claim` with `If-Match` + `Idempotency-Key` and 409 conflict recovery).
- **Ticket Workspace (`WorkspacePage`)**: equipment/location/department context, verbatim reported problem, preliminary findings, **Findings & verification** with honest cause (`ConfirmedCause`, `CauseUnconfirmed`, `NotApplicable`) vs. result (`VerifiedResolved`, `WorkaroundApplied`, `NotReproduced`, `Unresolved`) and mandatory evidence, **Pending next action** handover markers (`POST /api/v1/tickets/{id}/pending`), append-only work logs, audit trail, and server-gated resolution.
- **AI-assisted wording review (`Views/AiDraft`)**: explicit human-reviewed wording review for work logs (`POST /api/v1/ai/document-drafts`) with fact-preservation checks and draft-origin attribution.
- **Internal Asset Repair (`Views/Assets`)**: internal Goldtech asset lookup, repair history, and controlled component changes (`POST /api/v1/assets/{id}/component-changes`).
- **Product RMA Technical Assessment (`Views/Rma`)**: customer/retailer RMA assessment workflow (`POST /api/v1/product-service-cases/{id}/assessment`) and printable service report document (`ServiceReportDocumentConverter`).
- **Composition root**: real HTTP adapters by default; demo mode only with explicit `--demo` (`Goldtech.Desktop.Core/Composition/WorkbenchServices.cs`).

Docs: `docs/design-mapping.md`, `docs/evidence.md`, `docs/contract-requests.md`, `docs/windows-acceptance-checklist.md`.

## Run

- Real API: set `GOLDTECH_API_BASE`, or put `goldtech.settings.json` containing `{ "apiBaseUrl": "https://..." }` beside the executable (the variable wins; a wrong file stops the app). Optional `"portalBaseUrl"` or `GOLDTECH_PORTAL_BASE` configures the Web Portal origin for `Record request (Web)` (defaults to the API origin when same-origin). Addresses must be an origin only (HTTPS, or plain HTTP only for localhost; default `https://localhost:7443/`). The session token lives in memory only.
- Approved servers: either setting may only name this computer (loopback) or an origin built into the app with `-p:GoldtechApprovedApiOrigins=https://api.example.test` (several joined with `%3B`; empty by default). Anything else stops the app with a configuration message. `tools/package-windows.py --approved-origins` (same list, `;` separated) checks it against the assembly and records it in `provenance.json`.
- Demo preview: `Goldtech.Desktop.exe --demo` uses a synthetic in-memory adapter with a visible DEMO banner (account `technician.demo`, any password). Not integration evidence.

## Layout

| Project | Target | Purpose |
|---|---|---|
| `Goldtech.Desktop.Core` | `net10.0` | Models, ports, `HttpTicketApi`/`HttpAuthApi`/Asset/RMA/AI adapters, session, view models, demo adapters (no WPF; builds and tests on Linux) |
| `Goldtech.Desktop.Core.Tests` | `net10.0` | xUnit: mocked view-model/adapter/XAML-lint tests (`Kind=Mock`), contract tests (`Kind=Contract`), and opt-in real-backend tests (`Kind=Integration`) |
| `Goldtech.Desktop` | `net10.0-windows` | WPF-UI shell, views, themes, design tokens |
| `Goldtech.Desktop.SmokeTests` | `net10.0-windows` | Automated runtime smoke host (same app assembly; not shipped); used by `tools/wine-smoke.sh` and Windows CI |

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

1. Source/unit: Core tests, XAML accessibility lint, OpenAPI contract guard, format, and vulnerable-package scan on any host (see `docs/evidence.md`).
2. Native Windows build: `windows` job in `.github/workflows/dotnet.yml`. A Linux cross-target build is **not** a Windows test.
3. Native Windows runtime/UI smoke: **not performed on Linux** (`NATIVE_WINDOWS_UI_UNVERIFIED`). Wine is not proof of WPF support; see `docs/wine-experiment.md` and `docs/ci-proposal.md`.
