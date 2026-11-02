# SPEC-005 — Technical plan

## Architecture and relevant ADRs
ADR-0004 (AI drafting), ADR-0002, ADR-0005. Port `IAiDraftApi` and models in `Goldtech.Desktop.Core/AiDraft` (PROPOSED, issue #10); `AiDraftEditorViewModel` as an explicit state machine (Idle, Requesting, Suggested, NeedsClarification, Editing, Accepted, Discarded, Failed); a deterministic `FactPreservation` analyzer; `DemoAiDraftApi` (word-preserving clean-up, `--demo` only); XAML dual-pane view in `Goldtech.Desktop/Views/AiDraft`. The host record's existing save path (for example the work-log command) is injected as a delegate, so AI code can never persist anything itself.

## API contract / schema / data ownership
**Blocked until published.** Needed: the draft endpoint, bounded input/output lengths, error codes (AI-specific vs general), `needs_clarification`, warnings. The client sends only text and a record id; the backend loads permitted context.

## Authorization, validation, concurrency and audit
Server authorizes the record before any model call. Accept uses the record's ETag and idempotency key like any write.

## Dependencies and infrastructure
No client AI dependency. Server-side model runtime is out of scope here (ADR-0004).

## Tests and observable evidence
View-model tests: no persistence before accept, Accept disabled until confirmed, discard leaves original, duplicate-click guard, cancellation, failure keeps manual path, `needs_clarification`, plain-text rendering. Hint helper tests on `tests/ai/evaluation-cases.json` cases (negation, quantities, identifiers). Stub-adapter tests; real-backend tests once available; smoke-harness phase.

## Rollout/rollback, migrations and operational impact
Client only; no AI path is required for any other workflow, so rollback is removing the entry point.

## Alternative designs and trade-offs
Inline auto-suggest while typing (rejected: unrequested calls, uncontrolled data egress). Local on-device model in the client (rejected: ADR-0004 keeps inference behind the backend).
