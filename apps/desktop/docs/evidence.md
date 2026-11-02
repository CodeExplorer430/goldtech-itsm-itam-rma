# Desktop verification evidence

Date: 2026-11-02. Host: Ubuntu 24.04.5, .NET SDK 10.0.403 (root `global.json` pin from backend PR #1). Branch `feat/wpf-http-adapter`. Status flags: **`NATIVE_WINDOWS_UI_UNVERIFIED`** (no interactive Windows host); Wine result is experimental only.

| Layer | Check | Command | Result |
|---|---|---|---|
| 1 Unit (mock) | Core view models, HTTP adapter (stub handler), errors, options, composition (no-demo-fallback), OpenAPI contract drift guard | `dotnet test Goldtech.Desktop.Core.Tests -c Release` | **240 passed, 0 failed, 9 skipped** (9 = integration, skipped without env; 249 total; integrated head `feat/wpf-modules-integration`). Ticket core is 91 of these. Round 4 added: bearer token sent to the configured API origin only (3 foreign-origin cases), error text never echoes token or server text, late write cannot overwrite a newly opened ticket |
| 1 Format | | `EnableWindowsTargeting=true dotnet format Goldtech.Desktop.slnx --verify-no-changes` | exit 0 |
| 1 Packages | | `dotnet list <project> package --vulnerable --include-transitive` | none (Core, Tests) |
| 1 Cross-target build incl. WPF XAML compile | | `EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx -c Release` | 0 warnings, 0 errors. **Not a Windows test** |
| Repo | Bootstrap | `python3 scripts/verify.py --scope bootstrap` | PASS |
| **Real backend** (re-run 2026-11-02 after the origin-scoped `BearerHandler` change, backend `50c4a29`) | 9 integration tests against PR #1 API (commit `50c4a29`) with a throwaway PostgreSQL 18 container, 3 synthetic accounts, HTTPS with a pinned self-signed cert | `GOLDTECH_API_URL=https://localhost:17443/ GOLDTECH_IT_PASSWORD=<env> GOLDTECH_IT_TLS_CERT=<pem> dotnet test Goldtech.Desktop.Core.Tests --filter "Kind=Integration"` | **9 passed, 0 failed, 0 skipped** |
| 1 Dependency locks | `packages.lock.json` for all 4 desktop projects (win-x64 graph included via `RuntimeIdentifiers`) | `dotnet restore Goldtech.Desktop.slnx --locked-mode`; `dotnet publish -r win-x64 --self-contained -p:RestoreLockedMode=true` | both succeed on Linux. **Windows restore not yet verified** (CI is that proof). `-p:RestorePackagesWithLockFile=false` now fails with `NU1005` |
| 1 Module application layers (mock) | Asset repair, RMA assessment, AI editor: PROPOSED ports (issues #8, #9, #10), demo fixtures only, no HTTP adapter. Real mode = unavailable with reason | tests in `Goldtech.Desktop.Core.Tests` (`Asset*`, `Rma*`, `AiDraft*`, `ModuleCapability*`, `TicketDetailAiEditor*`, `WorkbenchSafety*`) | all pass; **mock only, no backend or model evidence** |
| Review | Independent read-only review of the integrated head (agent, not a human) | static reading + build + tests | 0 blockers; 8 majors, of which 5 fixed in code with tests (hidden-section Ctrl+S/Ctrl+Enter writes, note saved twice beside the AI editor, module data kept across sign-out/user switch, RMA draft lost on list navigation, controls reachable under the login overlay) plus data-bearing text blocks no longer overridden by fixed accessible names |
| 2 Native Windows build | CI `windows` job | see PR checks | pending until pushed |
| 3 Windows runtime/UI smoke | startup, navigation, login, queue, edit, error states | `Goldtech.Desktop.SmokeTests.exe --demo` (same harness) | **NOT RUN on Windows** (`NATIVE_WINDOWS_UI_UNVERIFIED`). CI addition proposed in `ci-proposal.md`; even a hosted-runner pass would be automated, non-interactive evidence. Layout at 100-150% scaling, screen-reader and real keyboard/mouse behavior unverified |
| Wine (experimental) | fresh dedicated prefix, self-contained win-x64 publish, real app + 25-check smoke harness at LogPixels 96 and 144 | `apps/desktop/tools/wine-smoke.sh` | `WINE_VERDICT=PASS` (run 3): app alive 40 s, harness 22 PASS / 0 FAIL / 3 INFO per run. 150% was **not** actually exercised (WPF stayed at 1.00). See `wine-experiment.md`. **Not Windows evidence** |

## Known gaps from the integrated-head review (not fixed, tracked)
- No live-region announcements: `AutomationProperties.LiveSetting` alone does nothing in WPF; async results and errors are not announced by screen readers.
- RMA assessment layout uses fixed column widths and is clipped at the 1000 px minimum window width; the queue summary card is also tight there. Not yet visually checked at 100-150% DPI.
- Several visible button labels differ from their accessible names (WCAG 2.5.3 label in name); no high-contrast theme support; no focus move on section or module switches.
- SPEC-003 AC-A (open the linked asset from the ticket workspace) has no navigation path yet; assets are opened from the module. Printable report and print path (SPEC-004) have no test.
- `Kind` traits missing on `CompositionTests`, `ApiBasicsTests`, `OpenApiContractTests`; `CompositionTests` opens a loopback socket.
- Contrast ratios of all token pairs actually used were computed by the reviewer and pass 4.5:1 (lowest 4.87).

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
