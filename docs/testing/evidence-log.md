# Evidence log

**Bootstrap archive created:** 2026-11-01 (Asia/Manila context). This log describes local generation checks only.

- `python3 scripts/verify.py --scope bootstrap`: PASS after fixing an overly strict check marker.
- Python script syntax compile: PASS (`python -m compileall`).
- Markdown source checks for Pandoc DOCX: PASS; four DOCX exports generated and PNG-rendered for visual inspection.
- YAML parse: see `bootstrap-validation.json` for packaging-phase result.
- .NET build/test, WPF UI, Flutter, Docker and JS dependency-backed build: NOT RUN (SDKs/network unavailable).
- GitHub workflows, remote repo, PR, CI status, full integration, local model: NOT CREATED/EXECUTED.

Before accepting product code, rerun the precise platform gates on provisioned hosts and record actual evidence.

## A–B backend branch — 2026-11-01

Branch: `feat/backend-ab`, isolated worktree `goldtech-backend-ab`. Synthetic PostgreSQL database only; no company data or production services accessed. User approved the proposed pilot design and implementation; client acceptance and human auth/schema merge review remain pending.

- `python3 scripts/verify.py --scope bootstrap`: PASS.
- `ConnectionStrings__Database=<isolated synthetic test database> python3 scripts/verify.py --scope api`: PASS. Locked restore; Release build **0 warnings, 0 errors**; **17 tests passed, 0 failed, 0 skipped**, final test duration 3 seconds.
- Tests exercise clean-schema migration, lifecycle/history, scoped access, manual intake permissions, stale-write rollback, concurrent writers, idempotency/revoked access, login/logout, disabled users, security stamp changes, cookie CSRF/malformed auth, pagination/offset cursors, live/ready outages, HTTPS enforcement, error correlation and database-enforced immutable audit.
- Generated OpenAPI is compared structurally against the running backend in a passing test. Synthetic integration fixtures live in `docs/api/examples/`.
- `dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --verify-no-changes --no-restore`: PASS; `git diff --check`: PASS.
- `dotnet list tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj package --vulnerable --include-transitive`: no vulnerable packages reported by current sources.
- `gitleaks dir . --no-banner --redact --exit-code 1` (local8.29.1): PASS. Pinned CI container8.30.0 content scan: PASS, no leaks. A synthetic retry-key fixture triggered the newer heuristic initially; using conventional UUID example keys resolved it without suppressions.
- Docker API image build: PASS. Compose configuration validation: PASS with synthetic variables.
- Independent agent review identified and drove fixes for malformed-header CSRF, security-stamp revocation, retry visibility, assignment audit identity, composite pagination and non-UTC cursor handling. This does not replace required human technical review.
- Handwritten files remain below500 lines. EF-generated snapshot/designer files are exempt because they are reproducible migration artifacts; review model and migration SQL together.

Remote CI results will be attached to the PR. Native Windows UI tests, web/mobile build and end-to-end AC-01, production deployment, backup restore against a real pilot, and AI inference have not been executed for this change. Assets/RMA/AI are subsequent reviewed milestones, not implemented features.

Remote verification for commit `26be47c`: [backend and native Windows build](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/41305404311) PASS; [bootstrap and content secret scan](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/41305404232) PASS. CI identified deprecated Node20 action-runtime annotations; follow-up pins verified official checkout7.0.1/setup-dotnet6.0.0 commits using Node24 and fixed runner OS labels. Final checks are recorded on [PR1](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/1). Test container and local API stopped; synthetic test database retained, no volumes pruned.

## PR1 contract/security remediation — 2026-11-02

User approved revised pilot invariant: separately saved technician verification before resolution. Formal independent human security/schema approval is still absent; PR1 must remain open. No client-owned source changed; no production infrastructure accessed.

- Bootstrap and locked restore PASS. `python3 scripts/verify.py --scope api` with an isolated synthetic PostgreSQL connection: Release build0 warnings/errors;32 tests passed,0 failed/skipped (6s). Includes full OpenAPI snapshot equality.
- Regression coverage adds diagnosis cycle/invalidation/history and resource-scoped reads; technician manual intake, canonical sources, duplicate/expired retry behavior, expired sessions, lockout and concurrent logout.
- Upgrade test migrates an owned synthetic schema from InitialPilot to VerifiedDiagnosis, preserving legacy resolved narrative/status/version/audit with cycle1 and no invented diagnosis; pending model/migration checks PASS. Original migration unchanged. Diagnosis update/delete rejected by an added PostgreSQL trigger.
- `node scripts/smoke-same-origin.mjs` with isolated `_test` database: PASS. Real TLS-to-TLS Host-preserving proxy, trusted per-run certificate, cross-origin cookie login denied, JSON CSRF retrieval, missing-token write denied, valid write accepted, logout revocation. Not a browser UI test. Added same command to CI.
- `dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --verify-no-changes --no-restore`: PASS; `git diff --check`: PASS.
- Current dependency audit: no vulnerable packages reported. Pinned Gitleaks8.30.0 content scan: no leaks. No vulnerability suppressions or test disabling.
- Runtime-role separation documented for operator review; existing synthetic test credentials are not evidence of production least-privilege deployment. No production upgrade, restore, or deployment acceptance is claimed.

Final-head remote checks and contract handoff links will be recorded on PR1. Merge remains gated on explicit independent human review of the final auth/schema changes. Next asset, field inspection, RMA and AI branches start after PR1 acceptance.

## Product service / RMA slice — 2026-11-02

Branch feat/product-service, isolated worktree goldtech-rma-sprint; user-approved development spec SPEC-008 (not Goldtech operational acceptance). No client source or production services touched.

- `python3 scripts/verify.py --scope bootstrap`:PASS.
- `ConnectionStrings__Database=<isolated goldtech_rma_test> python3 scripts/verify.py --scope api`:locked restore PASS; Release build0warnings/errors;37 PostgreSQL tests passed0failed0skipped (28s), including five RMA tests and strict generated OpenAPI equality.
- RMA coverage: full intake/assignment/start/draft/complete/release; original product/intake data retained; blank report signature fields; forbidden role/resource access; stale/missing versions; completion without findings; missing external release references; technician release denied; postcompletion edit denied; concurrent retry and assignment; distinct server refs; retry payload mismatch; invalid input/page bounds; PostgreSQL immutable-history trigger rejection.
- Migration-preservation suite also applies ProductService after initial ticket data, retains original title/narrative/status/version/audit and reports no pending migrations/model differences.
- `dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --verify-no-changes --no-restore`:PASS; `git diff --check`:PASS.
- Dependency audit:current sources report no vulnerable packages. Tracked-source pinned Gitleaks scan is recorded with the PR. Human authorization/schema review required before merge. Windows/client UI and production restore/deployment are not verified by these tests.

Peer-review follow-up: AI module owner independently identified a multi-query report consistency race. All product-service GETs now use a repeatable-read snapshot. A deterministic regression pauses the report after its case query, completes a concurrent authorized release, then asserts the report retains both the old case status and old RMA facet while a fresh GET shows the committed release. Six RMA tests passed before the final full-suite run. Initial head5c067a0 remote API/Windows/bootstrap checks passed; final-head results are recorded on PR18.

Final local product-service follow-up gate: locked restore PASS, Release build0warnings/errors,38 tests passed0failed0skipped (14s), full formatter completed and indexed-source pinned secret scan reports no leaks. Deterministic report/release race regression is included; original ticket migration preservation and strict OpenAPI equality remain passing.
## Asset registry slice — 2026-11-02

Branch feat/asset-registry, stacked on backend50c4a29. User-approved development defaults, pending human auth/schema risk acceptance. Contract/spec fixtures committed before code. No client or production changes.

- Bootstrap PASS. Locked restore and Release build0warnings/errors.
- Real isolated PostgreSQL18: `python3 scripts/verify.py --scope api` PASS39tests0failed0skipped (23s). Includes7asset regression tests, existing migration-preservation/model checks and strict published OpenAPI equality.
- Asset tests cover roles, server-issued tag rejection/uniqueness, QR entropy format and scope, unknown QR404, token minimization, custody history/revocation, Supervisor technical assignment, invalid target, missing/stale ETags, competing writes, identical/changed retries, immutable DB audit and bounded scoped pagination.
- `dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --no-restore` completed; `git diff --cached --check` clean.
- Dependency audit reported no vulnerable packages. Pinned Gitleaks8.30.0 scan of indexed source reported no leaks.
- Original migration files preserved; additive AssetRegistry creates InternalAssets, AssetHistory and tag sequence plus UPDATE/DELETE trigger. Down migration removes these new tables and is destructive; not an automatic rollback. No production restore/deployment or UI acceptance claimed.
- Inspections, component replacement, asset metadata editing, QR rotation/revocation, printable labels and cross-client UI integration remain separate slices. No endpoint is claimed beyond the published contract.

Remote CI and peer-review evidence are attached to this slice's PR. Human authentication/schema review is required before merge, including AssetAdmin provisioning and runtime database privileges.

## Assigned asset inspections and component repair history — 2026-11-03

Branch feat/asset-technical-history, stacked on asset registry PR17. Contract committed before implementation; fixtures and OpenAPI publish the actual asset-context operations. Human authorization/schema risk acceptance remains required; no client source or production infrastructure touched.

- Bootstrap PASS; locked restore and Release build0warnings/errors. `python3 scripts/verify.py --scope api` against project-owned synthetic PostgreSQL18:44passed0failed0skipped (10s), including strict OpenAPI and original migration preservation/model checks.
-5technical regression scenarios verify scoped observations without condition/diagnosis inference; old/current component and actor retention; invalid changes/occupied slots; identical retry and global active-component race (one winner); known componentUUID cannot bypass sourceasset scope; and a forced DB audit-insert failure after removal flush leaves assetversion/oldinstallation/componentcount/repairactivity unchanged.
- UPDATE inspection and DELETE component-change rows rejected by PostgreSQL triggers. Active-component and active-slot uniqueness enforced by filtered indexes. Descriptive serials deliberately are not claimed globally unique; authoritative componentUUIDs must be reused for known parts.
- Formatting completed, diff hygiene clean, dependency audit no vulnerabilities, pinned Gitleaks8.30.0 indexed-source scan no leaks.
- Initial query-ordering translation regression was found by integration tests and corrected by ordering the joined source before typed projection; no test weakened.
- No Windows UI/device, production leastprivilege/restore, generic repair workflow, stock inventory, ticket-to-asset linking or deployment is claimed. Component changes are immutable attributed repair-activity records; they do not resolve tickets or infer diagnosis. Runtime grants and destructive down-migration boundary documented.

Remote current-head CI and peer-review evidence are recorded on the focused technical-history PR. The asset test container is isolated and synthetic; its retained database is not a production migration/backup proof.

## Asset technical report data — 2026-11-03

Branch feat/asset-technical-report stacked after PR22. No new role/schema/migration and no client code. JSON-only source data, no PDF/UI claim. Contract committed before implementation.

- Own isolated PostgreSQL18 database goldtech_asset_reports_test on task container port55439; not shared with AI/composition databases.
- `python3 scripts/verify.py --scope api`: PASS47tests0failed0skipped (10s); locked restore/Release build0warnings/errors, strict generated OpenAPI equality and inherited migration-preservation checks.
-3report tests prove persisted asset/component/history values, blank physical signature/approval fields, no QR secret or inferred diagnosis/condition, bounded independent pages with cursors, foreign/anonymous denial, invalid bounds and stale source precondition.
- Deterministic SQL-interceptor race pauses after the first report asset SELECT, commits a new inspection/version by real authorized API, resumes and asserts report oldversion+oldhistory while actual latest state has the new inspection. One read-only RepeatableRead transaction covers each report; pagination across requests is explicitly not a frozen unlimited export.
- Formatting completed; diff hygiene clean; dependency audit no vulnerabilities; indexed-source pinned Gitleaks8.30.0 scan PASS (no leaks). No production restore/deployment/native UI/device acceptance is implied. Runtime role and schema approval gate is inherited from the stacked asset branches.
