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
