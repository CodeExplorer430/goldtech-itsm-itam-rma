# SPEC-004 — Technical plan

## Architecture and relevant ADRs
ADR-0002, ADR-0003 (separate types and keys for customer products), ADR-0005. Same layering as SPEC-002: port, models, codec, HTTP adapter and view models in `Goldtech.Desktop.Core/Rma/`, XAML in `Goldtech.Desktop/Views/Rma/`. Navigation entry "Product RMA"; the module factory is `RmaAssessmentModule.Create(demo, session, http)` (demo content only with `--demo`, `Unavailable("API client not configured")` without an HTTP client, never a fallback from real to demo).

## API contract / schema / data ownership
Published candidate contract (`docs/api/product-service.md`, base `/api/v1/product-service-cases`): `GET` list (`after`, `limit` up to 100), `GET /{id}` (ETag), `GET /{id}/history`, `GET /{id}/report`, `POST /{id}/start`, `/assessment`, `/complete` (all `If-Match` + `Idempotency-Key`). Intake, assign and release routes exist but are **not** used by WPF. `HttpRmaAssessmentApi` is checked against the pinned OpenAPI snapshot (requests and canned responses). Types stay separate from internal assets. The server fields `findings`, `disposition`, `evidence` are plain text; `AssessmentTextCodec` presents them as rows, diagnosis, recommendation and action lines and keeps unrecognised text raw.

## Authorization, validation, concurrency and audit
The server is authoritative (assigned technician only; 404 for other cases; 403 turns the view read-only). Quoted ETag as If-Match, one Idempotency-Key per logical submission, busy guard, 412 keeps input and offers a reload, immutable server events (history).

## Dependencies and infrastructure
Printing: WPF `FlowDocument` rendered from the server report data; no new package. No schema or infrastructure change.

## Tests and observable evidence
Mock: adapter tests with the contract-checking stub, codec round-trip/hostile/fuzz tests, view-model and boundary tests. Integration (composed API, synthetic accounts): list/find/start/save/reload/append/complete, 409/412/replay, report semantics, 404/403 for other roles, staff release (test-only). Print layout review on Windows remains a required quality gate (unverified).

## Rollout/rollback, migrations and operational impact
Client only; rollback = revert.

## Alternative designs and trade-offs
One generic equipment model (rejected by ADR-0003). Dropping the structured rows (rejected: approved design and technician workflow need them; the codec keeps them without inventing a field). A separate "append action" write (rejected: the server saves findings, disposition and evidence together, so actions are queued and saved with the assessment).
