# ADR-0007 — Freeze the pilot ticket contract and require saved diagnosis

**Date:** 2026-11-02
**Status:** User-approved development plan; client operational validation and independent technical review remain pending. No production authorization is implied.

## Context

Client integration requires a single authoritative vocabulary and explicit technical-work prerequisites. Free-text resolution and historic diagnoses must not silently substitute for a technician's verified diagnosis of the current work cycle. Historical UI vocabulary and module roles cannot expand backend permissions.

## Decision

Freeze `/api/v1` ticket statuses as Open, Assigned, InProgress, Resolved and Closed; source channels as Web, Phone, Viber, WalkIn and VoIP. Map legacy client labels Submitted → Open and EmployeePortal → Web at the client boundary; these are compatibility mappings, not additional stored canonical values. Generate and review OpenAPI/fixtures before owners consume contract revisions.

Permit Technician and Supervisor manual intake for an existing enabled requester while deriving reportedBy from authentication. Preserve requester-or-assigned-technician visibility and supervisor queue/assignment authority. Creating a ticket for another person grants no additional visibility. AssetAdmin grants no ticket privileges by itself.

Add findings `{text}` and diagnosis `{diagnosis,evidence}` commands for the assigned Technician in InProgress. Both use the established ETag/idempotency transaction contract. A diagnosis command saves an attributed verified revision with evidence and current WorkCycle; it cannot be inferred from findings, work logs, AI output or resolution text. Keep the legacy resolution body `{text}` but reject resolution with 409 `diagnosis_required` unless a saved verified diagnosis exists for that cycle.

Saving new findings clears active diagnosis verification. WorkCycle starts at 1. Reopening increments WorkCycle and clears VerifiedDiagnosisId, retaining prior revisions. A historical diagnosis is never automatically reverified for a new cycle. The ticket response adds Findings, WorkCycle and VerifiedDiagnosisId (JSON camelCase); client updates must account for the resolution gate as a behavior change, despite the additive response fields.

## Integration and review consequences

Coordinate changes through the committed compatibility matrix and reviewed OpenAPI; do not silently change API semantics while clients consume an earlier snapshot. Client owners implement UI/token/CSRF and vocabulary adaptations in their owned paths. Backend proof does not claim end-to-end client acceptance. Auth, schema and contract changes require independent human technical review before merge. Runtime uses a nonowner PostgreSQL login; migration/DDL credentials remain operator-only.

## Practical workflow amendment — 2026-12-11

**Date:** 2026-12-11 (Asia/Manila). **Status:** Owner-approved academic pilot contract amendment (`docs/requirements/practical-workflow-alignment.md`). Preserves all 2026-11-02 decisions above unless explicitly extended below; independent human technical review and client operational validation remain required.

### Canonical vocabulary preserved
- Retain the exact five canonical ticket statuses (`Open`, `Assigned`, `InProgress`, `Resolved`, `Closed`) and five source channels (`Web`, `Phone`, `Viber`, `WalkIn`, `VoIP`). Do not add a sixth ticket status (such as `Pending` or `Waiting`).
- `AssetAdmin` and `ServiceStaff` remain separate module roles granting no ticket privileges on their own; composable multi-role accounts (e.g., `Supervisor` + `Technician`) are governed by `ADR-0006`.

### Additive intake context and scoped directory lookup (`WFA-01`, `WFA-02`)
- Extend `POST /api/v1/tickets` and `Ticket` responses with optional bounded fields `equipmentReference`, `location`, and `department`. Existing callers omitting these fields remain compatible.
- Add scoped read-only directory routes returning enabled accounts only: `GET /api/v1/directory/requesters` (`Technician`/`Supervisor`) and `GET /api/v1/directory/technicians` (`Supervisor` only). Manual intake never auto-creates accounts from free text and retains duplicate guidance, `Idempotency-Key`, and creation-receipt semantics.

### Honest diagnosis verification and resolution gate (`WFA-04`)
- Extend `Diagnosis` (`POST /api/v1/tickets/{id}/diagnosis` and `GET /api/v1/tickets/{id}/diagnosis`) with additive `causeStatus` (`ConfirmedCause` | `CauseUnconfirmed` | `NotApplicable`) and `outcomeStatus` (`VerifiedResolved` | `WorkaroundApplied` | `NotReproduced` | `Unresolved`), keeping mandatory current-cycle `evidence` and `diagnosis` narrative.
- Resolution (`POST /api/v1/tickets/{id}/resolve`) continues using `{text}` and returns `409 diagnosis_required` unless a saved current-cycle verified diagnosis exists **and** `outcomeStatus != Unresolved`. This allows honest routine fixes (e.g., printer restart -> test page OK) with `CauseUnconfirmed` or `NotApplicable` and observed evidence without fabricating a root cause.
- Findings changes and reopen still invalidate active verification; neither clients nor AI may bypass or satisfy this gate.

### Minimized unassigned queue and atomic self-claim (`WFA-07`)
- Add `GET /api/v1/tickets/unassigned` (`Technician` and `Supervisor`) returning a bounded, minimized list of eligible `Open` unassigned tickets, explicitly withholding private `description`, `findings`, `verifiedDiagnosisId`, and technical history until claimed or assigned.
- Add `POST /api/v1/tickets/{id}/claim` (`Technician` only, `Open` unassigned tickets only) requiring `If-Match` and `Idempotency-Key`. Atomically transitions `Open → Assigned` with `technicianId = actor`; concurrent dual claims yield a single winner and no takeover of assigned tickets is permitted. `Supervisor` keeps full `assign` authority.

### Optional pending reason and Supervisor handover (`WFA-08`)
- Add `POST /api/v1/tickets/{id}/pending` (assigned `Technician` in `InProgress`, `If-Match` + `Idempotency-Key`) to set or clear optional `pendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded` or `null`) and optional `pendingNote`. Canonical status remains `InProgress`. Both fields auto-clear on `resolve` and never confer in-app purchase or management approval authority.
- Extend `POST /api/v1/tickets/{id}/assign` (`Supervisor` only, `If-Match` + `Idempotency-Key`) to allow handover reassignment from `InProgress → Assigned` (in addition to `Open` and `Assigned`), with attributed audit history and explicit restart by the receiving technician.

### Platform ownership and rollout (`WFA-05`)
- `ADR-0002` and `docs/architecture/platform-ownership.md` remain unchanged: Web owns the upgraded `/manual-intake` form, and WPF adds a toolbar `"Record request (Web)"` shortcut rather than a second ticket-creation write surface.
- Regenerate and verify `docs/api/openapi-v1.json`, synthetic fixtures, and runtime PostgreSQL grants alongside backend implementation before client owners consume the amended contract.
