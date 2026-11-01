# SPEC-002 — WPF technician work queue and ticket diagnosis

**Status:** Draft (requires human review; role, status and auth rules are unconfirmed)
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

- FR-001 Queue lists tickets returned by the API with id, title, status, priority, assignee, updated time.
- FR-002 Queue supports text search and status/priority filters; filtering is server-side where the contract provides it, otherwise applied to the loaded page and labelled as such.
- FR-003 Status and priority are shown with text and icon, never color alone.
- FR-004 Selecting a ticket opens a detail view that separates: reported problem (immutable original), technician findings, verified diagnosis, work logs, repair/resolution record, history.
- FR-005 Work logs are append-only from the client; each entry shows author and timestamp from the server.
- FR-006 Available transitions come from the server ticket representation. The client offers only those.
- FR-007 Resolve requires an explicit verified diagnosis AND resolution summary entered as separate fields; a work log or findings note alone never enables Resolve.
- FR-008 Writes carry the ticket version (ETag/If-Match). A 409 shows a conflict state, preserves the user's unsaved input, and offers reload.
- FR-009 Submissions are guarded against duplicates (command disabled while in flight; an idempotency key is sent once per logical submission).
- FR-010 401 triggers a session-expired state requiring re-authentication; 403 shows a read-only/forbidden message; 404 shows not-found; network/timeout shows a retryable error. Unsaved input is retained.
- FR-011 Long operations are cancellable; loading never blocks the UI thread.
- FR-012 Logs and error dialogs must not include ticket content, tokens, or personal data; show correlation id only.
- FR-013 Unsaved vs saved state is visible per editable section.
- FR-014 Keyboard: Ctrl+F focus search, F5 refresh, Ctrl+S save current section. Controls have automation names.

## Business rules and state transitions

Ticket statuses (presentation): `New`, `Assigned`, `InProgress`, `Resolved`, `Closed` (per `docs/design/design-system.md`). Allowed transitions are server-defined and unconfirmed; the client never hard-codes a transition table beyond the Resolve-field rule in FR-007.

## Acceptance criteria

- AC-A (AC-01/03) Given a technician with assigned tickets, When the queue loads, Then rows show id/title/status/priority and a failure shows a retryable error without crashing.
- AC-B (AC-04) Given a loaded queue, When the user searches or filters, Then only matching rows display and clearing restores all.
- AC-C (AC-05) Given a ticket with only a work log and no verified diagnosis, When viewing, Then Resolve is disabled and states why.
- AC-D (AC-06) Given a stale ticket version, When saving, Then a conflict is shown, input retained, no overwrite.
- AC-E (AC-07) Given a 401 response, When any call returns, Then session-expired state is raised and input retained.
- AC-F Given a double click on Add Work Log, Then exactly one request is sent.
- AC-G Given 403, Then editing controls are disabled and a message is shown.
- AC-H (AC-08) Given no AI feature in this slice, Then all documentation is fully manual.

## Failure, concurrency, audit and privacy behavior

Server records audit events and actor attribution; the client displays them. Synthetic data only in fixtures. Tokens held in memory only; no tokens in logs.

## Unanswered questions / explicit assumptions

1. Authentication/session for native clients (interactive OIDC vs API session). Until decided, the client uses an `ISessionProvider` port; PR 1 ships a fake.
2. Ticket status diagram, role matrix, priority/SLA authority (SPEC-001 blockers).
3. Queue listing, work log, history and transition endpoints do not exist; see `apps/desktop/docs/contract-requests.md`.
4. Until the API publishes OpenAPI, the client runs against a clearly labelled in-memory MOCK. **No end-to-end claim is made.**
