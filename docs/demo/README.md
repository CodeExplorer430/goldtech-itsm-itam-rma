# Frozen academic backend demo composition

This branch provides a verified development candidate assembled from the focused backend PRs. It is not a main merge, deployment approval or replacement for module review. Exact inputs and migration hashes are recorded in `composition-manifest.json`. The initial 68-test baseline was committed at `82eecc3`; this revision adds technical history, report data, reviewed-draft provenance, RMA narrative context and the final AI fidelity guards.

## Demonstrated behavior

The candidate exposes 38 OpenAPI paths. It combines authenticated ticket intake and lifecycle rules; server-issued asset tags and scoped opaque QR lookup; custody, assigned inspections and transactional component history; separate customer-product service intake, assessment and release records; bounded asset and RMA report data; and read-only ticket/RMA documentation drafting. Physical approval and signature fields remain external. Generated text never becomes an authoritative repair, diagnosis, approval or status change.

The complete isolated PostgreSQL/API suite passes **97 tests, zero failed and zero skipped**, with a Release build reporting zero warnings and errors. It includes resource denials, stale mutations, idempotency, audit-failure rollback, migration preservation, deterministic report/context snapshot races, unsafe AI output and independent model failure. The published OpenAPI equals the running API. These tests use synthetic records and injected inference adapters; actual Ollama measurements and their limits are documented separately under `docs/ai/` and in `docs/testing/evidence/ollama-2b-2026-11-03.json`. A final cold direct-inference fixture using the current prompt/options completed in 27.013 seconds, with approximately 2802.25 MiB sampled combined process RSS. It added only a comma and final period. This is one shared-host sample, not an authenticated API latency or guaranteed peak-memory measurement.

All twelve original migration/designer files are unchanged from their focused module branches. Only the shared EF model snapshot was reconciled for the union. EF reports no pending model changes. The migration test inserts a historical ticket and audit event under the first migration, applies the full current chain, and verifies the original data and versions remain intact. This is not evidence of production backup restoration or approval for destructive migrations.

## Reproduction

Use the .NET SDK pinned by `global.json` and an isolated PostgreSQL 18 database whose name ends in `_test`. Inject `ConnectionStrings__Database` locally; never use a shared or production database. Run:

```sh
python3 scripts/verify.py --scope api
dotnet format tests/Goldtech.Api.Tests/Goldtech.Api.Tests.csproj --verify-no-changes --no-restore
node scripts/smoke-same-origin.mjs
dotnet publish src/Goldtech.Api/Goldtech.Api.csproj -c Release --no-restore --self-contained false -p:UseAppHost=false -o .tmp/composition/publish
```

The proxy smoke uses temporary local TLS material and a synthetic provisioned account. Provisioning and migrations are explicit operator CLI actions (`--provision`, `--migrate`), not public endpoints. Start client-facing APIs only over trusted HTTPS; `/openapi/v1.json` is the candidate contract. Credentials, tokens and generated binaries stay outside tracked files.

## Integration gates

PR #1 remains open by explicit user instruction pending human technical sign-off. New role/schema and AI-security changes retain their own human review gates. This candidate does not certify current web/WPF/mobile source or interactive UI behavior. Each domain remains a separate focused PR; this branch is integration evidence only. Clients must agree the exact contract revision before adopting new endpoints. No client-owned source files were modified for this composition.
