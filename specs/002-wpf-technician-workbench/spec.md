# SPEC-002 — WPF technician work queue and ticket diagnosis

**Status:** Draft (human review required), amended 2026-12-11 for owner-approved practical workflow realignment (`docs/requirements/practical-workflow-alignment.md`). Contract consumed: `docs/api/openapi-v1.json` (originally @ `50c4a29`, updated for 2026-12-11 `ADR-0007` amendments); ADR-0006/0007
**Evidence classification:** proposed design (derived from SPEC-000, SPEC-001, ADR-0002, `docs/api/api-contract.md`, `docs/requirements/practical-workflow-alignment.md`; firsthand internship observations remain distinct from verified Goldtech company policy)
**Owner:** TBD (assign a named human; see `docs/engineering/team-ownership.md`)

## Context, problem and goals

Technicians need a native Windows workspace to see tickets assigned to or accessible by them, document technical work, and move a ticket through server-permitted transitions. The WPF Technical Service Workbench is a client only: the ASP.NET Core API is the sole policy authority (constitution, ADR-0002).

Goals for this slice (PR 1): application shell and navigation, Technician Work Queue, Ticket Diagnosis and Resolution (reported problem, findings, work logs, history, resolution).

## Non-goals and boundary conditions

- No ticket creation write surface, asset registration, service tag issuance, custody transfer, RMA intake/release (Web owns these per `platform-ownership.md` / `ADR-0002`). Per `WFA-05`, WPF provides a toolbar `"Record request (Web)"` shortcut to the authorized Web `/manual-intake` form rather than adding a second write surface in WPF.
- No direct PostgreSQL or Ollama access. No privileged shared credential in the package.
- No AI in this slice (follow-up PR, per `docs/ai/ai-documentation-assistant.md`).
- Asset/repair workspace and RMA technical assessment are follow-up slices.
- Hiding a control is never a security boundary; every action is re-authorized by the API.
- The client does not invent status rules: it renders transitions the server offers.

## Actors and resource-scope permissions

| Actor | Can (as decided by API) |
|---|---|
| Technician | List tickets assigned to them; browse minimized eligible-unassigned `Open` queue (`GET /api/v1/tickets/unassigned`, no private `description`/findings/history pre-claim); atomically self-claim `Open` unassigned tickets (`POST /api/v1/tickets/{id}/claim`); read assigned ticket; add work log; record findings; set/clear optional `PendingReason`/`PendingNote` while `InProgress`; save current-cycle diagnosis (`CauseStatus` + `OutcomeStatus` + `Evidence`); request permitted transitions; record resolution |
| Supervisor | Read permitted queue; look up enabled technicians (`GET /api/v1/directory/technicians`); assign or reassign technicians including `InProgress → Assigned` handover (`POST /api/v1/tickets/{id}/assign`). A hands-on IT Head holding `Supervisor` + `Technician` may perform technical work when assigned (roles are composable permissions, not job titles) |
| Other roles | Whatever the API returns; a 403/404 renders read-only or not-found state. `AssetAdmin` and `ServiceStaff` grant no ticket technical-work or supervisor authority |

Exact roles and assignment groups are **unconfirmed** (SPEC-001 blockers). Do not infer client acceptance.

## Requirements

- FR-001 Queue lists tickets returned by `GET /tickets` (paged) with short id, title, status, source and created time. Priority/assignee names are not in the contract.
- FR-002 Queue supports text search and a status filter, applied to the tickets loaded so far (the API has no filter parameters); "Load more" fetches the next page. The UI says so.
- FR-003 Status is shown with text and glyph, never color alone.
- FR-004 Selecting a ticket opens a detail view that separates: reported problem (immutable original plus optional `equipmentReference`, `location`, `department` when present), active `PendingReason`/`PendingNote` (when set), technician findings, verified diagnosis (with `CauseStatus`, `OutcomeStatus`, and `Evidence`), work logs, repair/resolution record, history.
- FR-005 Work logs are append-only from the client; each entry shows author and timestamp from the server.
- FR-006 Actions offered (claim, assign/handover, start, findings, pending reason, diagnosis, work log, resolve) are derived from status, role and assignee as a UI hint only; the API decides. A contract request asks for server-provided allowed actions.
- FR-007 Resolve is offered only with a SAVED verified diagnosis (with `Evidence` and `OutcomeStatus != Unresolved`) for the current work cycle, no unsaved findings/diagnosis edits, and a completed-work summary. Technicians may record honest routine fixes (e.g., printer restart -> test page OK) using `CauseStatus = CauseUnconfirmed` or `NotApplicable` with `OutcomeStatus = VerifiedResolved`, `WorkaroundApplied`, or `NotReproduced` without fabricating a root cause. Findings, work logs, AI drafts, or `OutcomeStatus = Unresolved` never enable Resolve. The API rejects missing or `Unresolved` verification with 409 `diagnosis_required`.
- FR-008 Writes send the ticket's quoted ETag as `If-Match`. A 412 shows a stale-version state, preserves unsaved input, and offers "reload latest". A 409 is a business-rule rejection (not a stale conflict) with its own message.
- FR-009 Submissions are guarded against duplicates (busy flag). One `Idempotency-Key` per logical submission; an identical retry (same operation, ETag and payload) reuses it, any change gets a new key.
- FR-010 Native sign-in with username/password returns an opaque eight-hour bearer held in memory only (never persisted or logged); sign-out revokes it. 401 shows the sign-in screen while keeping unsaved input for the same user and discarding it for a different user. 403 shows read-only; 404 not-found; network/timeout a retryable error.
- FR-011 Loading never blocks the UI thread; queue and ticket loads are cancellable and a newer request supersedes an older one. A started write is not cancelled (idempotent retry is safe).
- FR-012 Logs and error dialogs must not include ticket content, tokens, or personal data; show correlation id only.
- FR-013 Unsaved vs saved state is visible per editable section.
- FR-014 Keyboard: Ctrl+F focus search, F5 refresh, Ctrl+S save current section. Controls have automation names.
- FR-015 (WFA-05) Workbench toolbar provides a `"Record request (Web)"` shortcut that launches the configured Web `/manual-intake` URL in the user's browser, preserving Web intake ownership without adding a duplicate WPF ticket-creation write surface.
- FR-016 (WFA-07) Unassigned Queue tab/panel loads minimized eligible `Open` unassigned tickets from `GET /api/v1/tickets/unassigned` (never displaying private `description`, findings, or history pre-claim) and lets a `Technician` atomically claim a ticket via `POST /api/v1/tickets/{id}/claim` (`If-Match` + `Idempotency-Key`). Competing claims returning 409/412 show a clear conflict message and refresh the queue without taking over assigned tickets.
- FR-017 (WFA-08) While `InProgress`, the assigned Technician can set or clear an optional `PendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded`) and optional `PendingNote` via `POST /api/v1/tickets/{id}/pending` (`If-Match` + `Idempotency-Key`). Canonical status stays `InProgress`; the UI makes clear that `WaitingForExternalApproval` records external waiting state only and grants no in-app approval authority. `PendingReason`/`PendingNote` clear automatically on `resolve`.
- FR-018 (WFA-08) When a `Supervisor` reassigns an `InProgress` ticket via `POST /api/v1/tickets/{id}/assign` (`InProgress → Assigned` handover), the ticket moves cleanly to `Assigned` for the newly assigned technician; a displaced technician sees stale/unauthorized errors cleanly without silent overwrite.

## Business rules and state transitions

Ticket statuses (presentation): exact five canonical states `Open`, `Assigned`, `InProgress`, `Resolved`, `Closed` (frozen by ADR-0007; unknown values display as "Unknown"; no 6th `Pending` status). Transitions are server-defined: `Open → Assigned` via `Supervisor` `assign` or `Technician` self-claim (`claim`, unassigned only); `InProgress → Assigned` via `Supervisor` handover `assign`; `Assigned → InProgress → Resolved` by the assigned `Technician`; `Resolved → Closed/Assigned` by the `Requester`. `PendingReason`/`PendingNote` are optional metadata while `InProgress`, auto-cleared on `resolve`. The client mirrors rules as UI hints (FR-006) and never relies on them for authorization.

## Acceptance criteria

- AC-A (AC-01/03) Given a technician with assigned tickets, When the queue loads, Then rows show id/title/status/source and a failure shows a retryable error without crashing.
- AC-B (AC-04) Given a loaded queue, When the user searches or filters, Then only matching rows display and clearing restores all.
- AC-C (AC-05) Given a ticket with only a work log and no verified diagnosis, When viewing, Then Resolve is disabled and states why.
- AC-D (AC-06) Given a stale ETag (412), When saving, Then a stale-version state is shown, input retained, nothing overwritten; reloading keeps the input and a retry uses a new idempotency key.
- AC-E (AC-07) Given a 401 response, When any call returns, Then session-expired state is raised and input retained.
- AC-F Given a double click on Add Work Log, Then exactly one request is sent.
- AC-G Given 403, Then editing controls are disabled and a message is shown.
- AC-H (AC-08) Given no AI feature in this slice, Then all documentation is fully manual.
- AC-I (WFA-05) Given a technician or supervisor using the workbench, When clicking `"Record request (Web)"`, Then the configured Web `/manual-intake` page opens externally and WPF exposes no duplicate ticket-creation write endpoint.
- AC-J (WFA-04) Given an `InProgress` routine fix with unknown cause, When the technician saves a diagnosis with `CauseStatus = CauseUnconfirmed` (or `NotApplicable`), observed `Evidence`, and `OutcomeStatus = VerifiedResolved`, Then Resolve becomes enabled and succeeds; when `OutcomeStatus = Unresolved`, Resolve stays disabled and explains why (and the server returns 409 `diagnosis_required`).
- AC-K (WFA-07) Given eligible unassigned `Open` tickets, When viewing the unassigned queue, Then no private `description`, findings, or history are shown pre-claim; when claiming atomically, the ticket moves to the technician's assigned queue and a competing claim refreshes cleanly with no takeover.
- AC-L (WFA-08) Given an `InProgress` ticket, When setting `PendingReason` (e.g., `WaitingForParts` or `WaitingForExternalApproval`) and `PendingNote`, Then status stays `InProgress`, no approval control is offered, and resolving clears pending fields automatically; when a `Supervisor` hands over an `InProgress` ticket, status becomes `Assigned` for the new technician.

## Failure, concurrency, audit and privacy behavior

Server records audit events and actor attribution; the client displays them. Synthetic data only in fixtures. Tokens held in memory only; no tokens in logs.

## Unanswered questions / explicit assumptions

1. Authentication is the pilot session design in ADR-0006 (not organization identity); production identity is undecided.
2. Priority, ticket type, display names and server-side filters are not in the contract (`apps/desktop/docs/contract-requests.md`).
3. PR #1 is unmerged and awaiting human security review; the contract may change.
4. The in-memory demo adapter is available only with `--demo` and for tests. A real-backend run is recorded in `apps/desktop/docs/evidence.md`; Windows runtime/UI validation is still outstanding.
