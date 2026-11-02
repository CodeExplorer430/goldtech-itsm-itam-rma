# SPEC-004 — Technical plan

## Architecture and relevant ADRs
ADR-0002, ADR-0003 (separate types and keys for customer products), ADR-0005. Same layering as SPEC-002: ports and models in `Goldtech.Desktop.Core`, view models, XAML in `Goldtech.Desktop`. New navigation entry "Product RMA".

## API contract / schema / data ownership
**HTTP adapter blocked until published.** The client codes against `IRmaAssessmentApi` (PROPOSED, issue #9) with an in-memory demo implementation; no route is assumed. Needed: case lookup/read (intake data read-only), assessment save/complete, technical history, optionally print data. The proposed `POST /api/v1/product-service-cases/{id}/assessment` is the only candidate today. Types stay separate from internal assets in the client models.

## Authorization, validation, concurrency and audit
Server authoritative; ETag, idempotency and Problem Details mapping reuse existing client pieces.

## Dependencies and infrastructure
Printing: WPF `FlowDocument`/XPS or the API's document data (decision with the backend; no new package assumed).

## Tests and observable evidence
View-model state tests, adapter stub tests, real-backend tests once available, print layout review on Windows (required quality gate), smoke-harness phase.

## Rollout/rollback, migrations and operational impact
Client only; rollback = revert.

## Alternative designs and trade-offs
One generic equipment model (rejected by ADR-0003). Implementing against the proposed endpoint now (rejected: invented API).
