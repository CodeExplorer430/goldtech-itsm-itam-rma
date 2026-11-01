# SPEC-001 — Employee ticket to technician resolution

**Status:** User-approved academic pilot design (2026-11-01); client operational validation and independent technical review remain pending. Approval source: user selected local pilot accounts, pilot roles/lifecycle, A–B delivery first, then requested implementation of the resulting plan. This is not client acceptance or production authorization.

## Story and boundaries

An employee submits a ticket through web; the assigned technician documents work and resolution through WPF; the requester sees the same persisted history. The API is the sole policy authority. This backend slice publishes integration contracts and synthetic fixtures; it does not implement client screens or prove cross-platform acceptance. Android, assets, customer-product RMA and AI generation follow separate specifications. Internal assets remain distinct from customer products; physical approvals remain external.

## Pilot actors and permissions

- Requester: create own web tickets, read own tickets/history, close or reopen own resolved tickets.
- Technician: read assigned tickets/history, start assigned work, append work logs and resolve assigned tickets.
- Supervisor: read the queue and assign eligible technicians; manually record a ticket on behalf of an existing requester with its source channel and authenticated reporter.
- Operator: provision/disable accounts and manage roles outside public HTTP registration. No public self-registration or role administration endpoint.

Permissions are evaluated against authenticated identity and stored resources, never client application names or hidden controls. Unauthenticated requests return 401; inaccessible ticket IDs return 404. Role failures on visible resources return 403.

## Functional requirements

| ID | Required behavior | Contract / acceptance |
|---|---|---|
| T-01 | Local Identity accounts; secure web cookies with CSRF or revocable opaque native sessions; eight-hour fixed expiry | Auth routes; AC-T01 |
| T-02 | Create title/description with original text retained, requester, authenticated reporter and source channel | Create ticket; AC-T02 |
| T-03 | Resource-filtered list, detail and append-only history | Read routes; AC-T03 |
| T-04 | Supervisor assignment, assigned technician work and resolution | Command routes; AC-T04 |
| T-05 | Requester closes or reopens resolved ticket | Close/reopen; AC-T05 |
| T-06 | Explicit optimistic concurrency and bounded retry idempotency | ETag and idempotency policy; AC-T06 |
| T-07 | Ticket, version, history, audit and retry result commit atomically | PostgreSQL transaction; AC-T07 |

Lifecycle: `Open → Assigned → InProgress → Resolved → Closed`. Requester reopening is `Resolved → Assigned`, retaining the technician. Assignment/reassignment is allowed only in Open or Assigned, by supervisors. Resolution requires a narrative. No delete/cancel route, SLA automation, AI-triggered transition or retrospective claim of work performed is included.

## Integrity and security

Use UUID identifiers, UTC timestamps, bounded text, validated source/status values, PostgreSQL constraints and server-managed versions. Retain original narratives and append-only actor-attributed work logs/transition history. Require `If-Match` for existing-ticket writes: absent 428, stale 412; invalid lifecycle 409. Require `Idempotency-Key` on ticket commands: actor/operation-scoped identical retry replays its committed response; changed payload returns 409; retention 24 hours. Mutations and audit/history persist in one transaction.

Collect only synthetic data until privacy/retention decisions are authorized. Never log passwords, tokens, request narratives or company archives. Revocation applies on logout, account disablement and password/security-stamp changes. Model availability has no dependency in this slice.

## Acceptance scenarios

- **AC-T01:** An operator provisions synthetic users. Login works for cookie and native modes; CSRF-less cookie mutations fail; logout, expiry and account disablement deny subsequent use; bad credentials expose no account existence.
- **AC-T02:** Employee creation fixes requester/reporter server-side. Supervisor manual intake retains requester, source and reporter; unauthorized impersonation is rejected.
- **AC-T03:** Two unrelated requesters cannot read each other's tickets. Assigned technician sees the assigned queue; supervisor sees the permitted queue; pagination is bounded.
- **AC-T04:** Supervisor assigns; assigned technician starts, adds a work log and resolves with text. Unassigned technician, invalid transition and empty resolution are rejected without writes.
- **AC-T05:** Owner closes a resolved ticket or reopens it to Assigned with its technician retained. Other states/actors fail.
- **AC-T06:** Competing writes with the same ETag yield one commit and one stale response. A successful retry creates no duplicate ticket/log/audit; changed payload with the same key conflicts.
- **AC-T07:** A failed mutation/audit transaction leaves no partial state. Retrieval preserves original narrative and attributed history.

## Remaining review gates

Human technical review is mandatory before auth/schema merge. Current client roles, SLA, record retention, production hosting and release acceptance remain unverified. Web/WPF owners must separately integrate the published contract and execute AC-01; backend tests alone do not satisfy cross-platform acceptance.
