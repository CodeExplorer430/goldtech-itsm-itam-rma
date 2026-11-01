# SPEC-002 — WPF technician work queue and ticket diagnosis

**Status:** Draft (human review required). Contract consumed: `docs/api/openapi-v1.json` @ `50c4a29` (PR #1, itself pending security review); ADR-0006/0007
**Evidence classification:** proposed design (derived from SPEC-000, SPEC-001, ADR-0002, `docs/api/api-contract.md`)
**Owner:** TBD (assign a named human; see `docs/engineering/team-ownership.md`)

## Context, problem and goals

Technicians need a native Windows workspace to see tickets assigned to or accessible by them, document technical work, and move a ticket through server-permitted transitions. The WPF Technical Service Workbench is a client only: the ASP.NET Core API is the sole policy authority (constitution, ADR-0002).

Goals for this slice (PR 1): application shell and navigation, Technician Work Queue, Ticket Diagnosis and Resolution (reported problem, findings, work logs, history, resolution).

## Non-goals and boundary conditions

- No ticket creation, asset registration, service tag issuance, custody transfer, RMA intake/release (Web owns these).
- No direct PostgreSQL or Ollama access. No privileged shared credential in the package.
- No AI in this slice (follow-up PR, per `docs/ai/ai-documentation-assistant.md`).
- Asset/repair workspace and RMA technical assessment are follow-up slices.
- Hiding a control is never a security boundary; every action is re-authorized by the API.
- The client does not invent status rules: it renders transitions the server offers.

## Actors and resource-scope permissions

| Actor | Can (as decided by API) |
|---|---|
| Technician | List tickets assigned to / accessible by them; read ticket; add work log; record findings; request permitted transitions; record resolution |
| Other roles | Whatever the API returns; a 403/404 renders read-only or not-found state |

Exact roles and assignment groups are **unconfirmed** (SPEC-001 blockers). Do not infer client acceptance.

## Requirements

- FR-001 Queue lists tickets returned by `GET /tickets` (paged) with short id, title, status, source and created time. Priority/assignee names are not in the contract.
- FR-002 Queue supports text search and a status filter, applied to the tickets loaded so far (the API has no filter parameters); "Load more" fetches the next page. The UI says so.
- FR-003 Status is shown with text and glyph, never color alone.
- FR-004 Selecting a ticket opens a detail view that separates: reported problem (immutable original), technician findings, verified diagnosis, work logs, repair/resolution record, history.
- FR-005 Work logs are append-only from the client; each entry shows author and timestamp from the server.
- FR-006 Actions offered (start, findings, diagnosis, work log, resolve) are derived from status, role and assignee as a UI hint only; the API decides. A contract request asks for server-provided allowed actions.
- FR-007 Resolve is offered only with a SAVED verified diagnosis (with evidence) for the current work cycle, no unsaved findings/diagnosis edits, and a completed-work summary. Findings or work logs never enable it. The API additionally rejects with 409 `diagnosis_required`.
- FR-008 Writes send the ticket's quoted ETag as `If-Match`. A 412 shows a stale-version state, preserves unsaved input, and offers "reload latest". A 409 is a business-rule rejection (not a stale conflict) with its own message.
- FR-009 Submissions are guarded against duplicates (busy flag). One `Idempotency-Key` per logical submission; an identical retry (same operation, ETag and payload) reuses it, any change gets a new key.
- FR-010 Native sign-in with username/password returns an opaque eight-hour bearer held in memory only (never persisted or logged); sign-out revokes it. 401 shows the sign-in screen while keeping unsaved input for the same user and discarding it for a different user. 403 shows read-only; 404 not-found; network/timeout a retryable error.
- FR-011 Loading never blocks the UI thread; queue and ticket loads are cancellable and a newer request supersedes an older one. A started write is not cancelled (idempotent retry is safe).
- FR-012 Logs and error dialogs must not include ticket content, tokens, or personal data; show correlation id only.
- FR-013 Unsaved vs saved state is visible per editable section.
- FR-014 Keyboard: Ctrl+F focus search, F5 refresh, Ctrl+S save current section. Controls have automation names.

## Business rules and state transitions

Ticket statuses (presentation): `Open`, `Assigned`, `InProgress`, `Resolved`, `Closed` (frozen by ADR-0007; unknown values display as "Unknown"). Transitions are server-defined; only the assigned Technician can start, document and resolve. The client mirrors this as a UI hint (FR-006) and never relies on it for authorization.

## Acceptance criteria

- AC-A (AC-01/03) Given a technician with assigned tickets, When the queue loads, Then rows show id/title/status/source and a failure shows a retryable error without crashing.
- AC-B (AC-04) Given a loaded queue, When the user searches or filters, Then only matching rows display and clearing restores all.
- AC-C (AC-05) Given a ticket with only a work log and no verified diagnosis, When viewing, Then Resolve is disabled and states why.
- AC-D (AC-06) Given a stale ETag (412), When saving, Then a stale-version state is shown, input retained, nothing overwritten; reloading keeps the input and a retry uses a new idempotency key.
- AC-E (AC-07) Given a 401 response, When any call returns, Then session-expired state is raised and input retained.
- AC-F Given a double click on Add Work Log, Then exactly one request is sent.
- AC-G Given 403, Then editing controls are disabled and a message is shown.
- AC-H (AC-08) Given no AI feature in this slice, Then all documentation is fully manual.

## Failure, concurrency, audit and privacy behavior

Server records audit events and actor attribution; the client displays them. Synthetic data only in fixtures. Tokens held in memory only; no tokens in logs.

## Unanswered questions / explicit assumptions

1. Authentication is the pilot session design in ADR-0006 (not organization identity); production identity is undecided.
2. Priority, ticket type, display names and server-side filters are not in the contract (`apps/desktop/docs/contract-requests.md`).
3. PR #1 is unmerged and awaiting human security review; the contract may change.
4. The in-memory demo adapter is available only with `--demo` and for tests. A real-backend run is recorded in `apps/desktop/docs/evidence.md`; Windows runtime/UI validation is still outstanding.
