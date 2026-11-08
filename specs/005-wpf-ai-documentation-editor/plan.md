# SPEC-005 — Technical plan

## Architecture and relevant ADRs
ADR-0004 (AI drafting), ADR-0002, ADR-0005. Port `IAiDraftApi` and models in `Goldtech.Desktop.Core/AiDraft`; `HttpAiDraftApi` (real adapter for the published draft route; refuses RMA narratives and invalid input without sending); `AiDraftServices.Create(demo, http)` (real = Available + HTTP adapter when a client exists, else Unavailable "API client not configured", demo = labelled Demo; never a fallback); `AiDraftEditorViewModel` as an explicit state machine (Idle, Requesting, Suggested, NeedsClarification, Editing, Accepted, Discarded, Failed) plus a provenance partial (language, record version, server-echoed origin); a deterministic `FactPreservation` analyzer; `DemoAiDraftApi` (word-preserving clean-up, `--demo` only); XAML dual-pane view in `Goldtech.Desktop/Views/AiDraft`. The ticket workspace (`TicketDetailViewModel`) owns the editor: `OpenAiEditorCommand` seeds it from the work-log note and passes the accept delegate, which is the workspace's ordinary guarded work-log write (ETag, idempotency key, busy guard, conflict handling) with the draft origin attached, so AI code can never persist anything itself. While the editor is open the other writes are disabled; closing, switching tickets and sign-out abandon it.

## API contract / schema / data ownership
Consumes only the pinned candidate (`383d2df`): `POST /api/v1/ai/document-drafts`, the `draftOrigin` field of `POST /api/v1/tickets/{id}/worklogs`, and `GET /api/v1/tickets/{id}/draft-origins` (test verification only). The client sends the note, the ticket id and the ticket version it last read; the backend loads permitted context and checks the version. WPF adds no endpoint and stores nothing locally.

## Authorization, validation, concurrency and audit
Server authorizes the record (assigned enabled Technician, else 404) and the ticket version (428 missing, 412 stale) before any model call. Accept uses the record's ETag and idempotency key like any write; a 412 there is the ordinary conflict state.

## Dependencies and infrastructure
No client AI dependency. Server-side model runtime is out of scope here (ADR-0004).

## Tests and observable evidence
View-model tests: no persistence before accept, Accept disabled until confirmed, discard leaves original, duplicate-click guard, cancellation, failure keeps manual path, `needs_clarification`, plain-text rendering, origin only for AI-derived text, stale version, idempotency key per origin. Hint helper tests on `tests/ai/evaluation-cases.json` cases (negation, quantities, identifiers). Adapter tests with the contract-checking stub (route, body, mapping, every documented error status, malformed bodies, client timeout). Real-API integration tests against the composed candidate with the fake model runtime. Smoke-harness phase and Windows UI validation remain open.

## Rollout/rollback, migrations and operational impact
Client only; no AI path is required for any other workflow, so rollback is removing the entry point.

## Alternative designs and trade-offs
Inline auto-suggest while typing (rejected: unrequested calls, uncontrolled data egress). Local on-device model in the client (rejected: ADR-0004 keeps inference behind the backend).
