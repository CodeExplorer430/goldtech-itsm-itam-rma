# SPEC-003 — Technical plan

## Architecture and relevant ADRs
ADR-0002 (ownership), ADR-0003 (internal asset vs product), ADR-0005 (WPF Fluent). Same layering as SPEC-002: models and ports in `Goldtech.Desktop.Core`, view models with CommunityToolkit.Mvvm, XAML views in `Goldtech.Desktop`. Navigation entry "Internal asset repair" beside the work queue.

## API contract / schema / data ownership
**Published, development candidate `383d2df` (unreviewed).** `Assets/IAssetRepairApi.cs` is the port; `Assets/HttpAssetRepairApi.cs` is the production adapter; `Assets/DemoAssetRepairApi.cs` imitates the same contract for `--demo` only. Routes used:

| Use | Route |
|---|---|
| Scoped list | `GET /api/v1/assets?limit&after=<uuid>` |
| Asset and ETag | `GET /api/v1/assets/{id}` |
| QR lookup | `GET /api/v1/assets/qr/{token}` |
| Installed components | `GET /api/v1/assets/{id}/components?limit&after=<uuid>` |
| Component changes | `GET /api/v1/assets/{id}/component-changes?limit&after=<n>` |
| Asset history | `GET /api/v1/assets/{id}/history?limit&after=<n>` |
| Inspections (read-only) | `GET /api/v1/assets/{id}/inspections?limit&after=<n>` |
| Record a change | `POST /api/v1/assets/{id}/component-changes` with `If-Match` and `Idempotency-Key` |

Not used: registration, custody, assignment, inspection writes (other roles), the technical report (later work package). The pinned machine-readable contract is `apps/desktop/Goldtech.Desktop.Core.Tests/Contract/openapi-383d2df.json`; adapter tests run every request and canned response through it.

## Authorization, validation, concurrency and audit
Server authoritative. Client: ETag from the response header (else the quoted version) as `If-Match`; `IdempotencyKeys` reuse rules; Problem Details mapped by `ApiCall` (409 Rejected, 412 StaleVersion, 428 reported as a client defect). Client-side validation is input completeness and the documented length limits only. The note is composed deterministically (`ComponentChangeNotes`) and previewed before commit.

## Dependencies and infrastructure
No new packages. WPF UI controls already in use. Real adapter uses the shared `HttpClient` and bearer handler; the adapter never sees the token.

## Tests and observable evidence
Contract-checked adapter tests (`HttpAssetRepairApiTests`), view-model tests (`AssetRepairViewModelTests`, `AssetComponentChangeTests`, `AssetComponentChangeInputTests`, `AssetNotesComposerTests`), opt-in integration tests against the composed API (`AssetRepairIntegrationTests`, setup in `AssetSetup.cs`), smoke-harness phase for the view (lead). Commands and counts are recorded in the work-package report, not asserted here.

## Rollout/rollback, migrations and operational impact
Client only. Rollback = revert.

## Alternative designs and trade-offs
- Keep a local "repair record" per ticket: rejected, it would pretend to be server state; the contract has none.
- A separate server field for verification checks: not in the contract; they travel inside `notes` with a previewed, fixed format.
- Offering `installedComponentId` (reuse a known component): rejected, the client has no inventory and the server limits reuse to components previously installed within the caller's scope.
- Search route for tags: none exists; bounded client-side matching over the user's own scoped list, with an honest "not found in the first N" outcome.
