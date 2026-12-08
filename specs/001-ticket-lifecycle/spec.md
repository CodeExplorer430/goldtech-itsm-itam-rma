# SPEC-001 — Employee ticket to technician resolution

**Status:** User-approved academic pilot design (2026-11-01), amended by the user-approved diagnosis/contract plan (2026-11-02); client operational validation and independent technical review remain pending. Approval source: user selected local pilot accounts, pilot roles/lifecycle, A–B delivery first, then requested implementation of the resulting plan. This is not client acceptance or production authorization.

## Story and boundaries

An employee submits a ticket through web; the assigned technician documents work and resolution through WPF; the requester sees the intake, status history and resolution for their ticket. The API is the sole policy authority. This backend slice publishes integration contracts and synthetic fixtures; it does not implement client screens or prove cross-platform acceptance. Android, assets, customer-product RMA and AI generation follow separate specifications. Internal assets remain distinct from customer products; physical approvals remain external.

## Pilot actors and permissions

- Requester: create own web tickets, read own ticket intake, status history and resolution, close or reopen own resolved tickets.
- Technician: read assigned tickets/history, start assigned work, append work logs/findings, save evidence-backed verified diagnosis revisions and resolve assigned tickets. May perform manual intake for an existing enabled requester; this does not grant visibility to unassigned tickets or assignment privileges.
- Supervisor: read the queue and assign eligible technicians; manually record a ticket on behalf of an existing requester with its source channel and authenticated reporter.
- Operator: provision/disable accounts and manage roles outside public HTTP registration. No public self-registration or role administration endpoint.

All pilot roles may self-report as employees. AssetAdmin conveys no ticket manual-intake, technician, assignment or supervisor privileges. Permissions are evaluated against authenticated identity and stored resources, never client application names or hidden controls. Unauthenticated requests return 401; inaccessible ticket IDs return 404. Role failures on visible resources return 403.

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
| T-08 | Resolution requires a technician-saved verified diagnosis for the current work cycle, with evidence | Findings/diagnosis commands; AC-T08 |
| T-09 | Freeze canonical statuses/source values and document client compatibility | ADR-0007 and compatibility matrix; AC-T09 |

Lifecycle: `Open → Assigned → InProgress → Resolved → Closed`. Requester reopening is `Resolved → Assigned`, retaining the technician. Assignment/reassignment is allowed only in Open or Assigned, by supervisors. Resolution requires a narrative and a saved verified diagnosis linked to the current work cycle. Every reopen increments WorkCycle and clears VerifiedDiagnosisId; old diagnoses remain historical and cannot satisfy the new cycle. No delete/cancel route, SLA automation, AI-triggered transition or retrospective claim of work performed is included.

## Integrity and security

Use UUID identifiers, UTC timestamps, bounded text, validated source/status values, PostgreSQL constraints and server-managed versions. Retain original narratives, findings and append-only actor-attributed work logs/transition history. Findings alone, a work-log entry, resolution text or AI prose cannot establish verified diagnosis. Only the assigned Technician in InProgress may submit findings or save diagnosis with explicit evidence. Saving new findings clears active diagnosis verification; initial WorkCycle is 1. Saved diagnosis revisions retain actor, cycle and evidence; later revisions do not overwrite earlier records. Require `If-Match` for existing-ticket writes: absent 428, stale 412; invalid lifecycle 409. Require `Idempotency-Key` on ticket commands: actor/operation-scoped identical retry replays its committed response; changed payload returns 409; retention 24 hours. Mutations and audit/history persist in one transaction.

Collect only synthetic data until privacy/retention decisions are authorized. Never log passwords, tokens, request narratives or company archives. Revocation applies on logout, account disablement and password/security-stamp changes. Model availability has no dependency in this slice.

## Acceptance scenarios

- **AC-T01:** An operator provisions synthetic users. Login works for cookie and native modes; CSRF-less cookie mutations fail; logout, expiry and account disablement deny subsequent use; bad credentials expose no account existence.
- **AC-T02:** Employee creation fixes requester/reporter server-side. Technician/Supervisor manual intake for an existing enabled requester retains requester, source and reporter; unrelated requester and AssetAdmin impersonation are rejected. Intake returns a creation receipt and grants no new read/assignment scope; retries of the receipt require current intake authorization.
- **AC-T03:** Two unrelated requesters cannot read each other's tickets. Assigned technician sees the assigned queue; supervisor sees the permitted queue; pagination is bounded.
- **AC-T04:** Supervisor assigns; assigned technician starts, adds a work log, records findings, saves an evidence-backed diagnosis and resolves with text. Unassigned technician, invalid transition and empty resolution are rejected without writes.
- **AC-T05:** Owner closes a resolved ticket or reopens it to Assigned with its technician retained. WorkCycle increments and current verified diagnosis is invalidated on reopening while historical revisions remain. Other states/actors fail.
- **AC-T06:** Competing writes with the same ETag yield one commit and one stale response. A successful retry creates no duplicate ticket/log/audit; changed payload with the same key conflicts.
- **AC-T07:** A failed mutation/audit transaction leaves no partial state. Retrieval preserves original narrative and attributed history.

- **AC-T08:** Resolution using the legacy `{text}` body returns 409 `diagnosis_required` if no saved verified diagnosis exists for the current cycle. Save `{diagnosis,evidence}` as the assigned InProgress technician, then resolve successfully. Reopen and start again; the historical diagnosis must not authorize resolution. Read the current saved diagnosis through GET `/tickets/{id}/diagnosis` as the assigned technician or supervisor: typed 200 response with ticket ETag, 204 if no current diagnosis, 403 for requester-only access, 404 if inaccessible. WPF need not parse history text JSON. Invalid diagnosis/evidence returns 400 `invalid_diagnosis`. Findings/work logs never bypass this gate; stale, unauthorized and invalid diagnosis writes commit nothing.
- **AC-T09:** API statuses are exactly Open, Assigned, InProgress, Resolved, Closed; sources are Web, Phone, Viber, WalkIn, VoIP. Client legacy labels Submitted and EmployeePortal map to Open and Web before contract consumption. No AssetAdmin privilege is inferred. Generated OpenAPI and fixtures agree with runtime.

## Remaining review gates

Human technical review is mandatory before auth/schema merge. Current client roles, SLA, record retention, production hosting and release acceptance remain unverified. Web/WPF owners must separately integrate the published contract and execute AC-01; backend tests alone do not satisfy cross-platform acceptance.

### Requester privacy

The requester-only ticket view hides findings and the verified diagnosis identifier across lists, detail, write receipts and replay. Requester history shows intake, assignment and start without internal notes, resolution, close and reopen. Filter work logs, findings, diagnoses and unrecognized events before calculating page boundaries. Only the requester’s own ticket-description draft origins are visible to them. The assigned technician and supervisor retain full history, technical origins and diagnosis access under existing resource authorization. No stored data is changed. The resolution narrative is visible to the requester.

Acceptance: a requester can traverse the history with an unchanged cursor format and see every eligible event, including the resolution, while internal records do not affect page boundaries. Direct diagnosis returns 403 for a visible requester-owned ticket and 404 outside ticket scope. A technician who loses assignment can see technical history only if separately entitled as a supervisor. A replay must redact technical fields using current access even if the stored result predates this policy.
