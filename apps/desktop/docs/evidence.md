# Desktop verification evidence

Date: 2026-11-05 (Wine and integration re-run 2026-11-06 at `8be6998`). Host: Ubuntu 24.04, .NET SDK 10.0.403 (root `global.json`). Branch `feat/wpf-modules-integration` (PR #19). Contract: frozen backend development candidate `383d2df` (draft PR #26; **unmerged and unapproved**, PR #1 and the module PRs still need human review).
Status flags: **`NATIVE_WINDOWS_UI_UNVERIFIED`** (no interactive Windows host was available); Wine results are experimental only.

## Result summary (what is and is not evidenced)

| Layer | What it shows | Result |
|---|---|---|
| Unit / view-model / stub-contract tests | Core logic, HTTP adapters against canned responses checked against the pinned contract, XAML accessibility lint | **659 passed, 0 failed, 48 skipped** (the 48 are `Kind=Integration`, skipped without backend env). 2026-11-06 with backend env: 706 passed, 1 skipped (opt-in slow test); one 429 login-rate-limit failure in `ComposedHarnessTests` passed on retry |
| Real-API integration (`Kind=Integration`) | the real adapters + real view models against the **composed backend candidate** on a throwaway PostgreSQL 18, HTTPS with a pinned self-signed cert, 6 synthetic roles | **48 passed, 0 failed, 0 skipped** (includes the opt-in 35 s model-timeout test with `GOLDTECH_IT_SLOW=1`; without it 47 passed, 1 skipped) |
| Build | `EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx -c Release` | 0 warnings, 0 errors. **Cross-targeted compile, not a Windows test** |
| Format / locks / secrets | `dotnet format --verify-no-changes`, `dotnet restore --locked-mode`, pinned gitleaks image, `scripts/verify.py --scope bootstrap` | all clean / PASS |
| Self-contained publish (Linux host) | `dotnet publish -r win-x64 --self-contained -p:RestoreLockedMode=true` for app and smoke host | succeeds (app ~148 MB). Package zip + sha256 under git-ignored `TestResults/package/` |
| Wine (experimental) | real app + smoke harness: demo at LogPixels 96 and 144, plus a **real-API tier** against the composed backend | `WINE_VERDICT=PASS` on a clean tree (re-run 2026-11-06 at `8be6998`, run `20261106T022416Z`, details in `wine-experiment.md`; first run same day had a Tier 3 FAIL from an unseeded backend): demo harness 34/34 checks at both scales, **real-API harness 26/26** (login, queue, assets, asset detail, RMA cases, case detail, ticket detail, layout, names, live region, high contrast, focus) |
| Native Windows CI | restore, tests, publish, smoke on `windows-2025` | **NOT RUN.** Script `tools/verify-windows.ps1` and a ready-to-apply job are proposed in `ci-proposal.md`; workflows belong to the CI owner (PR #6, issue #7) |
| Native interactive UI | real keyboard/mouse, 100-150 % scaling, screen reader, Windows contrast themes | **NOT RUN** (`NATIVE_WINDOWS_UI_UNVERIFIED`) |

Wine caveats: Wine is not a supported WPF/.NET 10 runtime; WPF stayed at 1.00 scale even with LogPixels 144 (150 % is **not** actually exercised); the window was active under Wine's virtual desktop; high contrast was exercised by swapping the token set and system-colour brushes, not by a real Windows contrast theme. The real-API tier imports a throwaway certificate into the isolated prefix by an explicit harness-only opt-in; product TLS validation is untouched.

## Real-API scope (composed candidate `383d2df`, fake model runtime)

| Area | Tests | Covered |
|---|---|---|
| Tickets (existing) + harness | 11 | login, `/auth/me`, wrong password 401, logout revocation, assigned queue + paging, full workflow with the exact audit sequence, stale 412, replay, `diagnosis_required` 409, role 403s, revoked session, unreachable server; role seeding; bearer without CSRF |
| Assets | 15 | lookup by tag and QR token, install into an empty slot, 409 occupied slot with nothing written, replace via removal, removal only, identical retry replays (+1 change), changed payload same key, lost response, stale 412 then reload, other technician 404, custody-only / AssetAdmin / Supervisor read-only 403, inspections read-only, note stored equals the preview |
| RMA | 8 | list, start, save (codec accepted by the server), reload round-trip, completion gate 409 `assessment_required`, completion locks, stale 412, replay, report with blank signature fields, other technician 404, raw release by the technician 403, ServiceStaff release makes the case read-only, history |
| AI drafting | 14 | Taglish note drafted through the real adapter and view model, accepted through the real ticket path, **retained exactly once** with source and accepted text (`GET draft-origins`), edited accept, stale `sourceVersion` at generation and at accept (412, nothing saved, reload recovery), model outage / garbage / clarify / injection / credential inputs, 4001-character rejection, unassigned technician 404, supervisor/requester denied, 428, opt-in timeout |

**The AI success paths use `tools/fake-ollama.py`, a deterministic test double. They prove the client/API contract, authorization, versioning and persistence; they are not evidence of model quality or latency.** API log check after the run: no bearer tokens, passwords, user text or suggestion text; the backend's request log **does record QR tokens in the URL path** (finding for the backend owner).

## Review of the integrated head
An independent read-only agent review (not a human; all agent reviews share one GitHub login) found 0 blockers, 2 majors and 9 minors; fixed with tests:
RMA writes offered to non-assigned roles (now `IsAssignedTechnician`); half-filled component change discarded on switch/failed lookup (dirty guard + Discard); unsaved ticket input cleared on ticket switch (guard + message); late results after clear/sign-out (epochs); AI 401 not expiring the session; tag lookup using a list row ETag (fresh GET); reload hiding server changes to findings/disposition (visible notice); RMA list not reloading after a user switch; duplicate row accessible names; unbounded correlation text in messages.
**Not fixed:** list selection snap-back visual state in the RMA list is unverified on Windows; record lists are capped at 20 pages oldest-first (the UI says so).

## Accessibility and theming work (static + Wine-measured, not a screen-reader session)
- Tokens split into light and high-contrast sets with `DynamicResource` styles; `ThemeService` follows `SystemParameters.HighContrast`; unit lint asserts identical key sets.
- `LiveRegions` raises `LiveRegionChanged` for `ErrorText`/`LiveStatus` text (the smoke harness asserts the event count moves); focus moves into the page on section/module switch.
- `XamlAccessibilityLintTests` (runs on Linux CI): label-in-name, no fixed names on bound text, named inputs, DynamicResource brushes, no hard-coded colours, no fixed column over 300 px, live-region styles.
- Smoke phase Q1-Q5 checks layout at the 1000 px minimum width, accessible names computed from real automation peers, live regions, the high-contrast swap, and focus, with demo data and with real API data. Real-data screenshots exposed and led to fixes for an overflowing asset page, a truncated nav button, a squeezed queue Subject column and unnamed RMA form fields.
- **Still open:** no real screen-reader session, no Windows contrast-theme walkthrough, no 150 % scaling evidence, RMA print layout untested, SPEC-003 AC-A (ticket to asset navigation) has no route in the contract.

## Contract adoption notes (see `contract-mapping.md`)
Everything the contract does not publish was either dropped or represented as readable text in the free-text fields the contract does publish (RMA findings, evidence, disposition; asset change notes). Those text formats are **client conventions** awaiting backend/Web confirmation.

## 2026-12-08 design fidelity pass (branch `feat/wpf-design-fidelity`, code `7c40ca4`)
- `-warnaserror` Release cross-build: 0 warnings, 0 errors. Core.Tests without backend: 662 passed, 0 failed, 48 skipped.
- Real API: 48/48 `Kind=Integration` (with `GOLDTECH_IT_SLOW=1`) against PR #44 `fac3e81`, PostgreSQL 18 container, **fake model**, loopback TLS. PR #44 needs `Ai__Model` set before `composed-backend.sh up`.
- Wine run `20261208T053013Z`: demo harness 49 PASS / 0 FAIL / 4 INFO at both settings, real-API harness 38 PASS / 0 FAIL / 1 INFO. See `wine-experiment.md`.
- Screenshots (synthetic demo data, Wine): `screenshots/`.
- Native Windows (draft PR #52, [run 47995763828](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/47995763828), head `b8ab3fa`, Windows 10.0.26100, SDK 10.0.403): locked restore, build, **662/662** unit tests, self-contained publish, demo smoke **50 PASS / 0 FAIL / 3 INFO**, including one real OS-level F5 keystroke. Its first run failed 115 tests on CRLF conversion of the pinned contract snapshot (fixed by `.gitattributes`).
  - The runner work area is 1024x720: every wider size was clamped to about 1044, so **wide layouts are not evidenced on Windows**. Scale was 100% only.
- Known issues seen in the Windows renders: the queue grid shows a horizontal scrollbar at about 1044 px; the high-contrast shot is a simulated token swap with mismatched button colours and needs a real Windows contrast theme.
- Not run: human walkthrough, 125/150% scaling, screen reader, ngrok or shared gateway, real model.

## 2026-12-08 security, session and runtime completion

State when written: main `ba6abd9` (contains #51, #54, #72). #73 (session safety, head `824a0c9`) and #74 (AI disclosure, head `b327a72`) are **open**, waiting for human review. This section replaces the older summary table above for current status.

| Evidence level | `ba6abd9` via #72 (`f5ce60c`) | #73 `824a0c9` | #74 `b327a72` |
|---|---|---|---|
| Windows compile, unit, automated smoke (CI run) | pass (48036343948) | pass (48039160049) | pass (48039883252) |
| Unit tests (Linux, SDK 10.0.404) | 662/662 | 721/721 | 732/732 |
| Real API integration (local composed backend candidate `fac3e81`, fake model) | not rerun at this head | 48/48 | 48/48 |
| Real API integration (CI, backend from the same tree) | pass | pass | pass |
| Self-contained publish, runtime 10.0.15 | yes (package built at `e89daf6`, unsigned) | CI publish | CI publish |
| Wine smoke, demo data (experimental) | PASS | PASS | PASS |
| Interactive Windows 11 | **NOT RUN** | **NOT RUN** | **NOT RUN** |
| Real DPI 125/150 %, contrast themes, Narrator | **NOT RUN** | **NOT RUN** | **NOT RUN** |

- Vulnerabilities: the 44 desktop alerts (11 advisories in the .NET 10.0.14 runtime packs) are closed by SDK 10.0.404 (#53) plus the runtime floor check (#54). Open Dependabot alerts on 2026-12-08: 0. No suppressions.
- Smoke sizes: the CI runner's work area is 1024x720, so wide layouts are only exercised under Wine. Window-size simulations of 125/150 % screens are not DPI tests.
- Packaging: `tools/package-windows.py`; two publishes of one commit from separate directories on one machine were byte-identical (checked at `f8a2557`, SDK 10.0.403). Unsigned: no certificate exists.
- Not verified: the close, sign-out, log-off and crash dialogs added by #73 have no automated or interactive test; no external AI provider was exercised; web and mobile user interfaces were not run.
- Finding for the backend owner: a requester can read internal diagnosis and work-log text through `/tickets/{id}/history`. Confirm that is intended.
- Release: no package is a release candidate until #73 is merged and the Windows checklist (`windows-acceptance-checklist.md`) is recorded.

## 2026-12-08 release candidate stack (#73, #74, #79, #80)

State when written: main `ba6abd9`; all four pull requests **open and unmerged**. Candidate head is `0ec3526` (#80), which contains the other three. This section replaces the table above for current status.

| Head | Contains | CI (14 pass, 6 skipped each) | Unit tests |
|---|---|---|---|
| `15eb78d` (#73) | session safety | pass | 828 |
| `687e486` (#74) | + AI processing notice | pass | 846 |
| `30357d8` (#79) | + hosted-API settings, slow-server feedback | pass | 864 |
| `0ec3526` (#80) | + icon, About, queue layout | pass | 865 |

Evidence at `0ec3526`, by class:

- Linux, SDK 10.0.404: `-warnaserror` build 0 warnings, 0 errors; unit 865/865.
- Real API, **local** backend built from main `ba6abd9`, synthetic data, **fake model**, loopback TLS: integration 48/48 including the slow-model timeout.
- Native Windows, automated (CI run 48084683398, 1024x720, 100% scale): compile, unit, self-contained publish, demo smoke 67 PASS / 0 FAIL / 11 INFO. The close and sign-out message boxes are answered for real; the log-off message is **simulated**.
- Wine, experimental (run `20261208T144340Z`): demo harness PASS at 100% and at 150%, real-API harness PASS (sign-in, queue, ticket, assets, asset detail, RMA list and case; read paths only).
  - Since #79 the 150% tier really reports `dpiScale=1.50`; the earlier runs above did not. This is Wine scaling, not Windows DPI evidence.
- Package from `0ec3526`, built locally: `Goldtech.Desktop-1.0.0-win-x64.zip`, SHA-256 `ac3d978aad7351a31190ce987010a6b1cbebb2c76448d65181efcbdba3126ba9`, 405 files, runtime 10.0.15, clean tree, **unsigned**. It is a candidate from an unmerged commit, not a release.

Not done:

- **BLOCKED:** acceptance against the hosted Neon-backed API and a qualified model: no staging endpoint or accounts exist yet.
- **NOT RUN:** interactive Windows 11, real 125/150% DPI, contrast themes, Narrator, Explorer and taskbar icons, a real log-off (`windows-acceptance-checklist.md`).
- Known limit: after a lost answer, if the technician clears the box without reloading and types the same text again, the first request is repeated, so one entry is recorded; the screen says to check the history.
- The release package must be rebuilt from the merged main commit.

## 2026-12-09 merged main `f665bf7`

State when written: #73, #74, #79, #80 (merged as `80ab14d`), #82, #84 and #85 are **merged**. `main` is `f665bf7`; its tree is identical to the approved head of #85 (`a98b2e8`). This section replaces the two sections above for current status.

| Evidence | Result |
|---|---|
| CI on `a98b2e8` (same tree): compile, unit, automated Windows smoke, Linux desktop-to-API integration, API, backend, web, Flutter | all pass (the `api` job first failed to start for a GitHub billing reason, then passed on re-run) |
| Desktop unit tests (Linux, SDK 10.0.404) | 936/936, run counts match `infra/ci/test-inventory.json` |
| Desktop to real API, local backend, fake model | 48/48 including the slow-model case |
| `-warnaserror --no-incremental` builds | 0 warnings, 0 errors |
| Integrated local acceptance on `6d79451` (before #85), real HTTPS gateway, seeded synthetic data | API journey: ticket, diagnosis, resolve, requester redaction, asset and QR-token lookup, inspection, RMA intake, assessment, release, printable fields, negatives: pass |
| Same run, web screens of `main` | **fail**: asset register, RMA intake, RMA release, lists and label sheet do not match the API |
| Same run with PR #67 merged locally (not on `main`) | web: 10/10 browser checks; API journey 24 pass, 0 fail, 2 blocked (AI) |
| Wine smoke | last run at the `#80` head against backend `bfc9571`; **not rerun** at `f665bf7`, and never showed the AI consent box (demo mode reports local processing) |
| Package from `f665bf7` | `Goldtech.Desktop-1.0.0-win-x64.zip`, SHA-256 `27da4189fe79d7c8879b7e64f76efd93ae9a4ec00902c79d177c524138d196aa`, 405 files, **unsigned**, no hosted origin baked in (loopback only) |

Not done:

- **BLOCKED:** AI drafting on a real model (no qualified model), and cloud acceptance (no staging origin or accounts).
- **NOT RUN:** interactive Windows 11, real 125/150% DPI, contrast themes, Narrator; the WPF app and the Android camera scan were not part of the gateway acceptance run (the QR step looked the token up through the API only).
- **Web on `main` is broken for assets and RMA until #67 is merged.** The package above is the desktop only.

## Reproduction
```
# unit/contract/lint (no backend)
EnableWindowsTargeting=true dotnet test apps/desktop/Goldtech.Desktop.Core.Tests -c Release
# real backend: build the frozen candidate checkout, start the harness, run the integration tests
apps/desktop/tools/composed-backend.sh up <checkout-of-383d2df> <state-dir>
eval "$(apps/desktop/tools/composed-backend.sh env <state-dir>)"
dotnet test apps/desktop/Goldtech.Desktop.Core.Tests -c Release --filter "Kind=Integration"      # GOLDTECH_IT_SLOW=1 adds the 35 s timeout test
apps/desktop/tools/composed-backend.sh down <state-dir>
# experimental Wine run (add GOLDTECH_WINE_API_BASE/_USER/_PASSWORD/_CERT for the real-API tier)
apps/desktop/tools/wine-smoke.sh
```

## Not covered
Native Windows execution of anything above; timeout against a genuinely slow real server beyond the AI timeout test; 429 login limiting (handled by retry in the fixture); server restarts mid-write; concurrent two-client races beyond stale-ETag cases; real-model behaviour; production deployment or database role configuration.
