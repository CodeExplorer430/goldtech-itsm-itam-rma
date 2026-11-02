# SPEC-003 — Technical plan

## Architecture and relevant ADRs
ADR-0002 (ownership), ADR-0003 (internal asset vs product), ADR-0005 (WPF Fluent). Same layering as SPEC-002: models and ports in `Goldtech.Desktop.Core`, view models with CommunityToolkit.Mvvm, XAML views in `Goldtech.Desktop`. New navigation entry "Component trace" beside Work queue.

## API contract / schema / data ownership
**HTTP adapter blocked until published.** The application layer is written against a PROPOSED port (`Assets/IAssetRepairApi.cs`, issue #8) with an explicit demo adapter; real mode reports the module Unavailable and never falls back to demo. Needed: asset read by ticket/service tag, repair record create/read, component-change command, history read. Proposed in `docs/api/api-contract.md`: `POST /api/v1/repairs/{id}/component-changes`. The client will be written against the published OpenAPI only, with a drift test like `OpenApiContractTests`.

## Authorization, validation, concurrency and audit
Server authoritative. Client: ETag/`If-Match`, `Idempotency-Key` reuse rules from `IdempotencyKeys`, Problem Details mapping from `ApiCall`.

## Dependencies and infrastructure
No new packages expected. WPF UI controls already in use.

## Tests and observable evidence
View-model state tests (mock port), HTTP adapter stub tests, real-backend integration tests once an endpoint exists, smoke-harness phase for the new view.

## Rollout/rollback, migrations and operational impact
Client only. Rollback = revert.

## Alternative designs and trade-offs
Reusing the ticket workspace for component changes (rejected: separate technical record and history). Building an HTTP adapter against the proposed endpoint now (rejected: invented API). The view models and demo adapter use the proposal only behind `--demo`, so publishing the contract changes the adapter and models, not the workflow.
