# Synthetic staging sprint evidence — 2026-11-08

This is restricted academic staging, not Goldtech production approval. Infrastructure, authentication and domain-schema packages still require human review before merge. No deployment/provider credential or confidential input was used.

## Revisions and integration

Starting checkout `35e67e2eec5a82ec2c9931e6edb3cf491dbf87ca`; remote main `fa27380fa05fa65c98fa3973668ac4ebda01efbc`. Bootstrap passed before editing. Independent worktrees implemented gateway, AI, cloud and PowerShell packages. Shared Program/workflows/contracts were integrated serially.

Backend base `31f7011fc7b21ba7936b016b35bcc4de29bfa7ac` includes registry, inspections/components, technical reporting, product/RMA, replay authorization, drafting/originals, qualification and request-log privacy. Report work was already squashed into technical history; no module was recreated. AI adapter source commit `df4198c23c897344ca586e530b0d1406ae30a74b` extends that composition without a new domain migration.

Client owners' committed sources were merged locally: web/mobile/landing `5685405bf097e7c040c97e2c24677d8e70f3aa3a`, WPF `6876c8b0b9840eafcd576159e0496a4cb4dc1836`, and CI `b1a0bc60e26b1ccc51ccbf431f152be80fc6c35b`. Uncommitted client-owner changes were preserved. Final static images use clean `git archive` exports of the client SHA, not those dirty working directories. No UI implementation was edited by the integration owner.

Documentation-only PR #42 had passing api/repository/windows checks at exact head `35e67e2`. Guarded merge with `--match-head-commit` succeeded without bypass; resulting main is `e116156a8a1167f916e92ccb20aeb139c48d5aa5`, merged into the integration branch. This does not approve later sensitive packages.

## Observed checks

| Check | Exact command or operation | Observed result |
|---|---|---|
| Bootstrap | `python3 scripts/verify.py --scope bootstrap` | PASS |
| Proxy regression | `dotnet test tests/Goldtech.Api.Tests --no-restore --filter FullyQualifiedName~ProxyTests -v quiet` | 8 passed |
| Composed backend | Release `dotnet test` inside pinned SDK, isolated PostgreSQL network | At c229155: 132 passed, 1 contract snapshot failure, 0 skipped |
| Contract closure | Rebuilt focused `PublishedOpenApiMatchesRunningBackend` after freeze | 1 passed, 0 failed/skipped; closes that sole failure, not a second full-suite claim |
| Added CI privilege test | Focused `RuntimePrivilegeTests` in SDK sharing PostgreSQL namespace, separate `_test` DB | 1 passed, 0 failed/skipped; no compiler warnings/errors |
| Formatting | `dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --verify-no-changes --no-restore` | Exit 0 after formatting new proxy tests |
| Compose policy | `STAGING_TEST_ENV=infra/staging/.env.example python3 tests/staging/test_compose.py` | 3 passed; TLS/Ollama override `config --quiet` also passed |
| Images/start | Compose `build` and local TLS `up -d --wait --wait-timeout 120` | API, PostgreSQL and gateway healthy; web/landing running; only loopback 3000 published |
| HTTPS protocol | `python3 tests/staging/smoke.py --origin https://localhost:3000 --ca <task CA>` | Login, secure/HttpOnly/Strict cookie, CSRF issue/reject, ticket create/read, restoration, logout, native bearer revocation and wrong Origin passed |
| Chromium browser | `node tests/staging/browser-smoke.mjs` with CA-validated leaf-key pin and installed Chrome | Real UI login/ticket creation, cookie flags, reload restoration, CSRF rejection and logout passed |
| Gateway negative probes | CA-validated HTTPS requests | Wrong Host 421; spoofed forwarded headers left unauthorized 401; oversized body 413; login limit 429 |
| PowerShell | `pwsh -NoProfile -File tests/operations/Staging.Tests.ps1` | PASS, including multiple Docker executables, bounded exits, binary archive and override order |
| Real operations | `Staging.ps1` Validate, Backup, Reset `-WhatIf`; isolated `pg_restore` | All exit 0. Actual destructive reset was not run |
| Cloud guards | `python3 -m unittest discover -s infra/cloud/tests -v` | 11 passed, no provider credentials/network deployment |
| Qualification tests | `python3 -m unittest discover -s tests/ai -v` | 7 passed; authored reference screening is not model qualification |
| Captured fixtures | Unchanged generator against temporary loopback TLS API and fresh `_test` DB | 29 real asserted authenticated exchanges; fixture tests 3 passed |
| CI guard regression | `python3 -m unittest discover -s tests/ci -v` | 5 passed |
| Web | Locked npm install, `npm run check`, `npm test` | Build passed; 9 tests passed; install audit found 0 vulnerabilities |
| Landing | Locked npm install, `npm run check`, `npm test` | Build passed; 4 tests passed; install audit found 0 vulnerabilities |
| Flutter | `python3 scripts/verify.py --scope mobile` | Analyzer passed; 19 tests passed; no device acceptance inferred |
| Workflow syntax | `actionlint` for both staging workflows | Exit 0 |
| Secrets/whitespace | Scoped/staged Gitleaks with redaction; `git diff --check` | Current tracked tree and new changes: no leaks; whitespace clean |

The isolated restore matched the snapshot: 6 migrations, 2 tickets, 10 security events, 2 ticket-history rows. Archive mode was 0600. Runtime role had SELECT on tickets/history, no schema CREATE, no superuser, and no migration-history writes. Actual migration-history write and audit mutation attempts were rejected. Backup restores data; operator secrets and Data Protection keys have separate recovery responsibilities.

## Frozen contract

`docs/api/openapi-v1.json`: SHA256 `210e92912dd8e23178de39f42fb3e10910e6f25660e23ca653fa7de115d49276`, 38 paths. Captured JSON from the actual composed Docker API equals this document structurally. Nullable `provenance`/DraftProvenance is additive; clients must tolerate it. No endpoint ownership/state policy was changed. Client owners should consume this contract plus `docs/api/generated/runtime-fixtures.json`; capture provenance names exact API source revision `93c9094` and generator/hash. Synthetic fixture credentials/certificates and the temporary API/bridge were removed.

## Remaining gates

- Existing ngrok agent was inspected without changing it or creating another tunnel. Initial external HTTPS health returned 502 / ERR_NGROK_8012 with no listener. Tunnel access restrictions remain unverified. Current gateway uses local TLS; the existing HTTP-targeted tunnel is deliberately not enabled for authenticated workflows. External interoperability is NOT passed.
- Native Windows WPF GUI and actual Android cross-device flows remain unverified. Linux/Flutter/unit results and historical Wine results do not establish these gates. Client fallback defects in committed client work require their owners' fixes and review.
- No model/runtime qualification or remote inference occurred. Current resource pressure and unavailable host Ollama rule out credible larger-model claims. Remote adapters are off by default and restricted to explicitly enabled synthetic experiments; flags do not detect confidential content.
- Netlify/Render credentials, protected environment approval and actual deployment are absent. Render helper refuses activation until migration evidence binds the service/database target. Blueprint validation by the provider was not performed. No paid resources/billing or auto-deploy was enabled.
- Current PR head/merge-tree/main CI evidence must be read from GitHub after publishing. Local composition is not authorization to merge unreviewed auth/schema/infrastructure changes.

Private task artifacts, CA and backups remain outside Git under `/tmp/goldtech-*`; only synthetic data was created. Dedicated capture/restore/test databases remain for review. No unrelated Docker resources, global trust store, Wine/firewall configuration or ngrok agents were changed.

Additional history scan of 110 pre-existing candidate commits reported 11 generic-token matches in client mock/test/design history. The current tracked tree scan (3.25 MB) found no leaks. Those historical matches were not suppressed or history-rewritten; they remain a separate review item, not a claim of credential-free history.

PR #44 initial head ff02c44 had passing backend head/merge, Windows build/unit/automated smoke, web, repository, supplemental and staging checks. Flutter strict CI correctly rejected the old 17-case inventory after the owner branch added QR path encoding and failed-logout session tests. Local strict reproduction failed, then passed all 19 after adding exactly those two names (no removals) to infra/ci/test-inventory.json. CI negative tests remained 5/5. Final-head remote results are authoritative in the PR, not inferred from this earlier run.

Cloud guard follow-up e23bad0 rejects missing or auto-created unprotected staging environments before CI/provider access. It requires configured human reviewers and prevention of self-review; 11 focused tests passed. Latest probe of the unchanged HTTP-targeted ngrok agent returned external HTTPS400 while local TLS readiness stayed healthy, so tunnel interoperability remains blocked rather than inferred from agent status.

## Continuation — 2026-11-14

Bootstrap and current local HTTPS readiness passed again; the existing ngrok inspection endpoint was unavailable, so no external origin or restriction was inferred. PR #44 was still at ff02c44 with the two known CI failures; local 4f37484 already contained the exact 19-case mobile inventory correction and protected-environment metadata guard.

The interrupted worker's original unmodified local desktop run completed 48/48, confirming that the five CI AI failures depended on ordering rather than a universal failure. CI explicitly reported `ai_circuit_open` after intentional outage/garbage scenarios accumulated in the shared provider circuit. The test class now establishes a healthy authenticated control draft in its per-case lifecycle; production breaker, failure assertions, timeout scenario, and all 48 scenario names remain unchanged. The supported integration runner explicitly disables collection parallelism. A fresh isolated `goldtech_desktop_recovery_20261114_test` database and the pinned SDK ran the complete real desktop/API harness: 48 passed, zero failed/skipped, 48 seconds. This exercises a synthetic inference test double, not model qualification or interactive Windows acceptance. Staging data was not modified.

Continuation commands: `python3 /tmp/goldtech-run-desktop-recovery.py recovery` (private Docker harness invoking `python3 scripts/verify-desktop-integration.py .`), scoped desktop whitespace verification, `python3 -m unittest discover -s infra/cloud/tests -v` (11 passed), and `python3 -m unittest discover -s tests/ci -v` (5 passed). Private runner logs remain outside Git; no PostgreSQL port was published. Final-head remote CI is recorded in PR #44.
