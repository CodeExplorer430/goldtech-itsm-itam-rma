# Desktop verification evidence

Date: 2026-11-02. Host: Ubuntu 24.04, .NET SDK 10.0.403 (root `global.json` pin from backend PR #1). Branch `feat/wpf-http-adapter`.

| Layer | Check | Command | Result |
|---|---|---|---|
| 1 Unit (mock) | Core view models, HTTP adapter (stub handler), errors, options | `dotnet test Goldtech.Desktop.Core.Tests -c Release` | **78 passed, 0 failed, 9 skipped** (9 = integration, skipped without env) |
| 1 Format | | `EnableWindowsTargeting=true dotnet format Goldtech.Desktop.slnx --verify-no-changes` | exit 0 |
| 1 Packages | | `dotnet list <project> package --vulnerable --include-transitive` | none (Core, Tests) |
| 1 Cross-target build incl. WPF XAML compile | | `EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx -c Release` | 0 warnings, 0 errors. **Not a Windows test** |
| Repo | Bootstrap | `python3 scripts/verify.py --scope bootstrap` | PASS |
| **Real backend** | 9 integration tests against PR #1 API (commit `50c4a29`) with a throwaway PostgreSQL 18 container, 3 synthetic accounts, HTTPS with a pinned self-signed cert | `GOLDTECH_API_URL=https://localhost:17443/ GOLDTECH_IT_PASSWORD=<env> GOLDTECH_IT_TLS_CERT=<pem> dotnet test Goldtech.Desktop.Core.Tests --filter "Kind=Integration"` | **9 passed, 0 failed, 0 skipped** |
| 2 Native Windows build | CI `windows` job | see PR checks | pending until pushed |
| 3 Windows runtime/UI smoke | startup, navigation, login, queue, edit, error states | none | **NOT RUN** (no interactive Windows host). Layout at 100-150% scaling, screen-reader and keyboard behavior unverified |
| Wine | | none | **NOT ATTEMPTED**; would not count as proof |

## What the real-backend run covered
Login, `/auth/me` roles, wrong-password 401, logout then 401 (token revoked); queue shows only the technician's assigned tickets and honors page size; the
complete workflow (Assigned -> start -> findings -> work log -> verified diagnosis with evidence -> resolve) driven through the **real**
`LoginViewModel`/`WorkQueueViewModel`/`TicketDetailViewModel` and `HttpTicketApi`, with the exact server audit sequence
`create, assign, start, findings, worklogs, diagnosis, resolve`; stale ETag -> 412 and nothing written; repeated Idempotency-Key replays without a second
write; resolve without saved diagnosis -> 409 `diagnosis_required`; supervisor and requester get 403 on technician actions; a revoked session marks the shell
expired and keeps unsaved input; an unreachable server reports a network error. API log checked: no passwords or tokens.

## Not covered
Timeout against a slow real server, 429 login limiting, server restarts mid-write, concurrent two-client races beyond the stale-ETag case, WPF rendering.
The throwaway database was synthetic and is removed after the run (see cleanup note in the PR).
