# CI coverage and candidate integration architecture

**Design baseline:** backend `50c4a2947bebe32da190522cdf9207241f345d9f`. This document distinguishes normal event-tree verification from manually selected candidate integration. It does not assert that a new workflow has run or passed; attach actual workflow run URLs, checkout SHAs and result counts after execution. Neither mode changes client source ownership or authorizes merging PR1.

## Trees and reproducibility

| Mode | Source selection | Meaning |
|---|---|---|
| Normal pull request / main push | The workflow's event checkout (PR merge tree for pull_request; pushed revision for push) | Verify code actually included in that event. Record `git rev-parse HEAD` and the event/base/head identifiers in logs. Do not silently substitute a candidate client branch. |
| Explicit candidate validation | Backend event tree plus client paths extracted from the full selected immutable commit IDs below | Demonstrate compatibility of a deliberately composed candidate. The composition is CI scratch state, not a merge, branch update, accepted contract, or verification of all content in the source client commits. |

Approved candidate inputs for this architecture:

- Desktop: `418ad03ad0d5da8b19d68bf8d4f1f05695d2f6e8` — only `apps/desktop/` content.
- Web/mobile: `21ce76d892e4997aeab339e3b6cf1824c45cc488` — only `apps/web/` and `apps/mobile/` content.

Use exact immutable commit IDs, never an implicit moving branch tip. Fetch and verify the requested objects before extracting only the owned client paths. Keep backend code, API contract, migrations and root policy from the workflow's backend tree. Log the backend and candidate SHAs; upload bounded verification artifacts sufficient to identify the composition. Do not copy root workflows or policy from a client candidate. Empty candidate selection must retain the ordinary event tree.

A missing project, lockfile, native runner or integration capability must be reported as a gate limitation or failure; it must never produce a successful claim that an absent gate executed. PR checks certify only the tree and selected gates shown in their logs. Candidate success does not make the client's older-base PR CI successful; the owner must rebase after backend acceptance and rerun normal checks.

## Gates by platform

| Gate | Host / pinned toolchain | Checks and limits |
|---|---|---|
| Bootstrap / confidentiality | Linux | Structure/config checks and content secret scan; no compilation or end-to-end claim. |
| Backend | Linux, pinned .NET SDK and PostgreSQL 18 | Locked restore, formatting, warning-free Release build, real database tests, OpenAPI comparison, dependency audit and same-origin HTTPS proxy smoke. |
| Desktop unit and native build | Native Windows runner, pinned .NET SDK | Build the WPF target natively; run Core tests with `--filter "Kind!=Integration"`. Unit/mock tests do not prove backend connectivity; Windows compilation does not prove UI runtime behavior. |
| Desktop real-backend integration | Linux, pinned .NET SDK, PostgreSQL and real HTTPS API | Run Core tests with `--filter "Kind=Integration"` using provisioned synthetic accounts and explicit certificate pinning. Require exactly 9 discovered/executed integration tests, all passed and zero skipped. No Linux execution is a native WPF UI test. |
| Web | Linux, Node **26.11.1**, npm lockfile | `npm ci`, type/build check and configured tests. Browser/production smoke is separate; component/mock tests are not live backend acceptance. |
| Mobile | Linux, Flutter **3.47.5**, committed pubspec lockfile and Android host | Dependency restore, analysis, tests and configured Android build. A successful APK compile does not imply device, QR, backend field-task or deployment acceptance. |

Every job needs read-only default permissions, pinned action commits, explicit timeouts and bounded artifact retention. Keep secrets out of reports. CI synthetic passwords are not company credentials; actual pilot secrets stay in approved secret injection.

## Real desktop integration execution

At the pinned desktop candidate, `IntegrationTests` carries `Kind=Integration` and skips unless all three fixture variables exist:

- `GOLDTECH_API_URL`: real running HTTPS API base URL.
- `GOLDTECH_IT_PASSWORD`: password for synthetic `it-requester`, `it-supervisor`, `it-technician` accounts.
- `GOLDTECH_IT_TLS_CERT`: certificate file used for explicit pinning by the fixture.

Provision those users against a fresh isolated `_test` database, apply backend migrations explicitly and wait for readiness. Use a per-run localhost certificate rather than globally disabling TLS verification. Start the backend from the actual backend candidate under test. Capture its logs safely; do not publish credentials or tokens. Stop only this job's processes and clean only its scratch TLS resources.

Run:

```bash
dotnet test apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj \
  --configuration Release --filter 'Kind=Integration' \
  --logger 'trx;LogFileName=desktop-integration.trx'
```

Parse the TRX and fail for nonzero failures, any skipped/not-executed results, a discovery count other than **9**, or fewer than **9 passed**. A process exit code of zero is insufficient because this suite intentionally skips when fixture configuration is absent. If a future reviewed candidate changes test count, explicitly revise the expected count together with the candidate and explain the added/removed scenarios; do not weaken the guard to accept zero tests.

The nine named candidate scenarios are:

1. `Login_identity_wrong_password_and_logout_revocation`
2. `Technician_queue_lists_only_assigned_tickets_with_paging`
3. `Full_workflow_through_the_real_view_models_and_adapter`
4. `Stale_etag_is_rejected_with_stale_version_and_does_not_apply`
5. `Repeated_idempotency_key_replays_instead_of_writing_twice`
6. `Resolve_without_a_saved_diagnosis_is_rejected_by_the_server`
7. `Supervisor_and_requester_cannot_perform_technician_actions`
8. `Revoked_session_marks_the_shell_expired_and_keeps_unsaved_input`
9. `Disconnected_backend_is_reported_as_a_network_error`

Source: [candidate IntegrationTests.cs](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/blob/418ad03ad0d5da8b19d68bf8d4f1f05695d2f6e8/apps/desktop/Goldtech.Desktop.Core.Tests/IntegrationTests.cs), [candidate BackendFixture.cs](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/blob/418ad03ad0d5da8b19d68bf8d4f1f05695d2f6e8/apps/desktop/Goldtech.Desktop.Core.Tests/BackendFixture.cs).

## Evidence and acceptance boundaries

Backend candidate `50c4a29` has successful [backend/Windows verification](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/41348702531) and [bootstrap verification](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/41348702656). Those historic jobs did not execute this proposed composed candidate architecture; do not cite them as desktop candidate, web/mobile candidate or nine-test integration proof.

For each new run, record workflow commit, normal/candidate mode, backend SHA, selected client SHAs, runner/tool versions, commands, counts including skipped tests, artifacts and run URL. Report failures and missing gates explicitly. Native Windows UI smoke, real browser UI flow, Android device/QR acceptance, production proxy/least-privilege deployment and restore testing remain separate evidence requirements. Human authentication/schema approval for PR1 is still absent; no new asset/repair/field/RMA/AI domains begin before PR1 acceptance and separate specifications.

## Local implementation evidence — 2026-11-02

On disposable archives of the pinned candidates, before pushing CI:

- PowerShell desktop unit verifier on Linux:78 passed0 failed0 skipped; TRX validated. This is not native Windows execution.
- Linux desktop/API integration harness against this branch's backend and isolated PostgreSQL18:9 passed0 failed0 skipped; HTTPS certificate checked and TRX validated. Backend process stopped in finally.
- Node26.11.1:npmci,type/build check,Vitest8 passed; Flutter3.47.5:enforced lock restore,analyzer clean,7 real tests passed; no skipped tests and mobile lock unchanged.
- `actionlint` for both modified workflows:PASS. Python compilation and `git diff --check`:PASS.
- Backend matrix tests exact PR head and proposed merge commit; post-merge pushes test the actual main commit. Candidate checkout summaries identify which client projects are unmerged. No interactive UI/device acceptance is claimed.

Desktop restore currently has no committed dependency lock. The verifier deliberately reports this limitation and does not create locks in client-owned paths. The WPF owner must provide reviewed locks before claiming reproducible desktop dependency resolution. Node/npm and Flutter jobs require existing committed locks. CI remote results are recorded on the separate CI PR; these local results are not substitutes for Windows CI.

## Sprint correction: event trees and explicit composites

This section supersedes automatic selection above. Ordinary `clients.yml` uses only the event tree; missing projects/locks fail visibly and cannot cause old code to run. PR head and proposed merge backend gates remain separate. `composite.yml` requires the explicit `verify-composite-candidates` PR label and uses only full immutable manifest SHAs, rejecting pins that differ from current client PR heads. Candidate results are named Composite and never substitute for ordinary required statuses. Backend-owned configuration and OpenAPI are copied into sparse client-only checkouts; no candidate root policy is imported. Mobile has its own manifest key/path.

Desktop restore now enforces committed locks. Latest frozen desktop091-series candidate produced91 local unit tests with zero failures/skips; real integration still requires exactly9. Python validator tests reject zero, failed, skipped, missing, wrong-count and unsafe/ambiguous DB targets. Test DB parser accepts a deliberately restricted unquoted syntax, duplicate keys are rejected, and loopback/database suffix are mandatory. Hosted Windows publish/smoke is attempted separately with3-day synthetic report retention; failure is visible and never upgrades interactive acceptance.

Active main ruleset currently requires repository/api/windows. Stable api/windows aggregate jobs preserve those contexts while depending on actual underlying results. Ordinary client checks will remain red while their projects are absent from the backend tree; this is missing integration coverage, not a reason to fall back or suppress gates. The explicit composite may establish compatibility in parallel. Workflow validation passes actionlint; final head checks must be inspected after push.

## Sprint continuation — 2026-11-03

The non-owner audit permission regression passes against isolated PostgreSQL: a role granted SELECT/INSERT cannot UPDATE, DELETE, TRUNCATE, disable triggers or drop audit tables. Its test role/grants are rolled back. Full backend suite now passes33tests0failed0skipped, Release0warnings/errors. This proves the selected grant policy in a test; production role provisioning remains a separate operator task.

Peer review found the composite artifact name contained a forbidden pipe character. Smoke execution itself passed, but artifact upload failed. The artifact name is corrected to composite-windows-smoke; rerun required before claiming the composite green. Web/mobile pins are explicitly refreshed to the current reviewed PR2 head; the selector still rejects subsequent drift rather than silently following it. Missing projects on ordinary event-tree checks continue to fail visibly; they require client integration, not a test bypass.


## Same-origin disposable-database preflight correction

The HTTPS smoke now invokes the same `ci_safety.py` restricted connection parser as desktop integration before creating TLS scratch files, provisioning accounts or starting the API. No second JavaScript/Npgsql interpretation is maintained. Invalid or missing targets produce only a fixed diagnostic; connection strings and credentials are never echoed. Regression proof executes the real JavaScript entry point with duplicate Database keys and a remote host, validates the mutation-command sentinels themselves, then confirms no sentinel is reached and no synthetic credential is disclosed. Existing ambiguous-target and failed/skipped/missing evidence tests remain active.

Local verification on 2026-11-03: all three CI regression groups passed; locked .NET restore, format verification, Release build (zero warnings/errors), JavaScript syntax check, actionlint, bootstrap and diff whitespace checks passed. A dedicated PostgreSQL18 container on loopback port55441 with database `goldtech_ci_preflight_test` received the existing additive migrations. The real HTTPS proxy smoke passed cookie login, JSON CSRF, rejected and accepted writes, logout and revocation. Only synthetic records were used; this database was separate from the composition, asset and AI databases. This is local script verification, not new Windows or interactive UI evidence.

Backend workflow push concurrency now keys on the pushed SHA, retaining separate main-push verification; pull requests retain cancellation by PR ref. Ordinary client checks still use their event tree and remain visibly failed while client projects/locks are absent. Prior-head remote results (946b1c6) were inspected in AI advisory review5749065920: backend head/merge33each, composite91desktopunit/9integration/9web/17Flutter, all zero failed/skipped, plus automated Windows smoke with artifact retained. Those results do not certify this subsequent patch: inspect new current-head workflows after push. No approval, sensitive merge or main deployment is implied.


## Current client inventory and provenance — 2026-11-05

The explicit desktop candidate is PR #19 at 38e9297, replacing the historical PR #4 freeze. Its non-environment suite executed 240 tests locally with a locked restore against the frozen combined backend OpenAPI. The reviewed inventory records every test display name and rejects deletion, substitution or duplication. Web/mobile retain PR #2 at 9815394 with exact reviewed inventories of 9 and 17 tests; both suites passed actual local toolchain validation with no failures/skips. Desktop real-API integration remains exactly nine. These numbers are revision-specific, not permanent capacity targets; intentional scenario changes require a reviewed inventory update.

Both WPF compilation jobs now restore in locked mode before compiling without restore. Each successful source job retains a three-day JSON provenance artifact containing actual source/backend/tree/parent SHAs, workflow/run/job identifiers, OpenAPI/root configuration/dependency-lock hashes and the reviewed inventory hash. Composite provenance verifies the checkout SHA against the manifest. Candidate success remains separate from final-main verification. The current frozen desktop includes HTTP adapters; only the recorded test modes are verified, with model qualification and interactive UI acceptance remaining separate.

## Academic test artifact workflow

The focused artifact workflow runs on its stacked PR and builds no-secret pilot packages from explicit client candidates. Windows produces a self-contained unsigned win-x64 ZIP; pilot minimum support is Windows 11 24H2 x64. Android produces an arm64 release-mode APK with an explicitly verified Android Debug test certificate and checks the actual APK minimum SDK equals API24. These are academic test artifacts, not production releases. APK certificate details, signature status, source and overlay-input hashes, actual test evidence and per-artifact SHA256 are retained with the package for three days. No signing private key is uploaded.

Manual packaging after integration is limited to the exact current main SHA, and verifies successful current-main push workflows plus repository/api/windows checks. Candidate-composite success cannot satisfy this gate. Native automation is separate from interactive Windows/device acceptance; full module HTTP verification requires the separate 48-case composed backend suite. Production publication and formal publisher signing are excluded.

The current desktop candidate is PR #19 at `8be6998`: 659 unit cases use SHA256 of full xUnit scenario names, with `XUNIT_PRINT_MAX_STRING_LENGTH=0` as documented by https://xunit.net/docs/config-xunit-runner-json. Default truncated names collided for two theory rows; path-dependent TRX IDs are not used as portable identities. New HTTP adapters are present. Composed API integration requires its own reviewed backend candidate and must execute all current cases without skips; the historical nine-case gate does not certify the new module integration.
