# Frozen academic demo composition

This branch is a local verification composition, not a main merge, deployment approval, latest-client certification or replacement for the focused module PRs. Full immutable module inputs and original migration hashes are in composition-manifest.json.

Baseline proof (2026-11-03): locked restore; Release build0warnings/errors;68 PostgreSQL tests passed0failed0skipped (20s) on a new isolated goldtech_composition_test database at loopback55440;33 generated OpenAPI paths match runtime. A union EF model snapshot was regenerated after shared-file conflict resolution. A temporary CompositionEmptyCheck migration had empty Up/Down and was discarded; has-pending-model-changes reports none. Original module migration files are unchanged. Framework-dependent publish succeeded with UseAppHost=false; local output is .tmp/composition/publish, not committed binaries.

Shared composition glue unifies ServiceStaff/AssetAdmin provisioning, module configuration discovery, audit guards, route/DI registration and OpenAPI error/schema metadata. Each original domain migration remains a review unit. No destructive reconciliation migration was applied. Focused module approvals, sensitive human risk acceptance, browser/native UI and production restore/deployment remain separate gates.

The original AI module handles ticket report context. The typed RMA reader declaration alone is not working integration. Any subsequent RMA AI wiring must be a separately identified composition commit, explicit recordKind, authorized persisted source, version checks and focused negative tests. Locked report facts never become generated values.

Reproduce with .NET SDK pinned by global.json, PostgreSQL18 and a new synthetic `_test` database. Set ConnectionStrings__Database via local secret injection, then run `python3 scripts/verify.py --scope api`. Never point the test/migration commands at a shared or production database. Start the API only over trusted HTTPS for client operations; /openapi/v1.json is the authoritative composition contract. Seed identities only with operator environment variables, not tracked default passwords.

## RMA drafting composition extension

The follow-up RMA reader and explicit `recordKind` wiring now pass five focused PostgreSQL/API scenarios, including the deterministic snapshot race. The complete composition passes 86 tests after syncing the final numeric-comma fidelity guard from PR #20 with no failures or skips and a warning-free Release build. The generated contract matches the running API. This is synthetic development evidence for this composition, not approval of the pending module PRs or current client UI behavior. See `docs/api/rma-drafting-composition.md`.
