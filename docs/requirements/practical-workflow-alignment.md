# Practical workflow and documentation alignment — proposed implementation baseline

Date: 2026-12-10 (Asia/Manila). Basis: project owner's firsthand internship observations and latest product direction. This is a project requirements refinement, not independently verified company policy or production approval.

## Intent and limits
Goldtech International Distributors, Inc. is the sole client/beneficiary. Staff from affiliated businesses may request support within authorized scope. Do not infer asset ownership, tenant isolation requirements, group-wide deployment, current staff numbers or management approval from that support relationship. Existing inventories, forms, printed guides and service records exist but were inconsistently used during the internship. Traditional communication and paper approvals remain legitimate; the system makes work traceable without requiring new job titles, ITIL certification, SLA contracts, a separate service desk or change-management boards. Technical RBAC, audit, consent, concurrency and separation of internal assets from customer products remain intact.

## Proposed acceptance additions
- WFA-01: A requester can submit a simple problem description without diagnosis, framework terminology or a mandatory asset identifier. Authorized Technician/Supervisor can record requests received by Phone, VoIP, Viber or WalkIn on behalf of an existing enabled requester, retaining source, requester and authenticated reporter. No requirement for employee re-entry or official messaging/telephony integrations. Test each source against existing API.
- WFA-02: Review intake from the perspective of a technician interrupted at the repair bench. Prefer a short form with optional details, plain labels, safe defaults and a receipt. Target a first-time manual entry in 30–60 seconds in a timed usability exercise; this is a proposed design target, not an SLA. Provide explicit duplicate guidance; never silently merge tickets or fabricate timestamps. Urgent support can proceed in person; record actual times only where supported, distinguish later entry from original request, and do not bypass server authorization.
- WFA-03: Existing roles are permissions, not headcount. IT Head may also perform technical work when granted the appropriate role and assignment. Interns receive explicitly authorized, time-limited, least-privilege accounts and supervised duties; no blanket access or authority. Validate current permission behavior before proposing changes; do not add a new role solely for a job title.
- WFA-04: Review resolution gate for routine fixes, setup, preventive checks and unresolved cases. Preserve evidence and current-cycle verification; never force a fabricated root cause. Distinguish reported symptom, observed finding, work actually done, observed result and pending action. If the current contract cannot truthfully represent routine service with unknown cause, propose a narrowly scoped server-side transition/spec amendment with negative tests, not client bypass. Preserve requester privacy, close/reopen and existing paper processes. Do not invent waiting statuses or approval authority without reviewed scope.
- WFA-05: Keep web intake/asset administration/RMA intake-return, Windows technician work, Android field lookup/inspections. Check whether existing manual intake is sufficiently accessible from web for staff working at a bench; prefer a shortcut to the existing authorized web form before adding another write surface. No new direct database clients.
- WFA-06: Public copy uses ordinary workplace words; show fictional demo status clearly, avoid claiming company adoption or enterprise compliance. Do not publish the internal company list, staffing details or subjective employment allegations. Preserve authorized asset ownership and release controls.

## AI design target (bounded-v5 candidate, not accepted model)
Plain-language documentation editor for employees, hands-on technical support staff and interns; not a diagnostic chatbot or ITIL policy advisor. Use straightforward English, Filipino or Taglish matching the source. Prefer one or two useful short sentences for short intake/work logs; reports may use problem/checks/work done/result/pending only where supported. No padded headings, invented causes, repairs, approvals, advice, severity, SLA or process steps. Keep original source, evidence, negation, uncertainty, actor, task status, units and identifiers. Do not assume a person's education or capabilities from job title. Never translate unless a separate reviewed feature explicitly permits it. Do not send real data externally; retain consent, authorization, human review, qualification binding and ordinary save. AI remains disabled until accepted.
- WFA-AI-01: Evaluate walk-in/phone notes, printer/monitor/PC/software/network symptoms, quick fixes, routine setup/maintenance, part swaps, failed tests, pending spares and separate product RMA in English/Filipino/Taglish. Use fictional records, include incomplete and adversarial cases. Usefulness means easy to understand and materially clearer without changed facts, not length or jargon. No-op/punctuation-only/refusal receives no useful credit under the existing qualification protocol; do not force embellishment of already clear notes.
- WFA-AI-02: Preserve the existing public/held-out qualification baseline for comparison. Freeze independent additional workflow cases before tuning, review any policy/evaluator changes, rerun appropriate negative tests and rebind exact policy/model/prompt/options. Two real human reviewers and owner acceptance still required; no activation based on scalar pass rates.
- WFA-AI-03: Avoid hardcoding company list, staff counts, real anecdotes or internal policy into prompts. Pass only minimized authorized record context. No new schema, provider, role, external integration or state change unless justified by a verified gap and reviewed specification.

## Delivery
Landing copy can be reviewed and deployed separately from runtime changes. Reconcile the authoritative SRS/ADRs/specs and generated reading copies through the implementation owner after review; do not rewrite historical approval records. Keep the deployed system functional, freeze unrelated feature work, and test with actual users where available. Native Windows interactive acceptance and AI qualification remain separate gates.

## Owner-approved practical workflow realignment decisions — 2026-12-11

**Date:** 2026-12-11 (Asia/Manila). **Status:** Owner-approved academic pilot realignment extending the 2026-12-10 baseline above. Independent human technical review remains required before auth/schema/contract merge.

### Evidentiary distinction and publication boundaries
- Miguel's firsthand internship observations are recorded as firsthand experiential input and must remain clearly distinguished from verified current Goldtech company policy.
- Goldtech International Distributors, Inc. remains the sole client/beneficiary. Never publish confidential company lists, subjective employment allegations, internal staffing counts, or unverified corporate ownership claims.
- Historical approval records and dated observations in prior specs, ADRs, and evidence logs are preserved verbatim and extended with dated amendments rather than rewritten.

### Approved realignment decisions (`WFA-01` through `WFA-08`)

- **WFA-01 & WFA-02 — Practical multi-channel intake and scoped directory lookup:**
  - Retain all five canonical source channels (`Web`, `Phone`, `VoIP`, `Viber`, `WalkIn`).
  - Add bounded, role-scoped read-only directory lookup endpoints returning **enabled accounts only**: `GET /api/v1/directory/requesters` (`Technician` and `Supervisor`) and `GET /api/v1/directory/technicians` (`Supervisor` only). Never auto-create user identities from free text; operator provisioning remains the sole account-creation path.
  - Add optional intake context fields on ticket creation: `equipmentReference`, `location`, and `department`.
  - Retain the 30–60 second first-time manual-entry usability design target (non-SLA), explicit duplicate guidance (no silent merges or fabricated timestamps), transactional `Idempotency-Key` enforcement, and creation receipt response.
- **WFA-03 — Composable permission roles, not job titles:**
  - Roles are server-enforced permissions, not job positions or department hierarchy. An IT Head or lead may hold multiple roles (`Supervisor` + `Technician` [+ `AssetAdmin`]) without introducing new job-title roles.
  - Interns hold individually attributed, time-limited, least-privilege operator-provisioned accounts with immediate session revocation on disablement; no shared accounts or blanket authority.
- **WFA-04 — Honest diagnosis verification and resolution gate:**
  - Extend `Diagnosis` (`POST /api/v1/tickets/{id}/diagnosis` and `GET /api/v1/tickets/{id}/diagnosis`) with additive `CauseStatus` (`ConfirmedCause` | `CauseUnconfirmed` | `NotApplicable`) and `OutcomeStatus` (`VerifiedResolved` | `WorkaroundApplied` | `NotReproduced` | `Unresolved`), alongside mandatory current-cycle `Evidence`.
  - Resolution (`POST /api/v1/tickets/{id}/resolve`) requires a saved current-cycle verified diagnosis with `OutcomeStatus != Unresolved` (returning `409 diagnosis_required` when missing or `Unresolved`). This lets technicians truthfully document routine fixes (e.g., printer restart -> test page OK) without fabricating a root cause.
  - The gate is strictly server-enforced: never bypassed by clients and never satisfied by findings, work logs, or AI output.
- **WFA-05 — Platform ownership preserved:**
  - Retain `docs/architecture/platform-ownership.md` and `ADR-0002` unchanged. Web owns ticket intake via the upgraded `/manual-intake` page; WPF adds a toolbar `"Record request (Web)"` shortcut to that authorized Web form rather than introducing a second ticket-creation write surface in WPF.
- **WFA-06 — Plain public copy and demo disclosure:**
  - Public and showcase copy uses ordinary everyday workplace language and clearly discloses fictional student-demo status without claiming company adoption, enterprise compliance, or publishing restricted details.
- **WFA-07 (Approved amendment) — Minimized eligible-unassigned queue and atomic self-claim:**
  - Add `GET /api/v1/tickets/unassigned` returning a minimized, bounded list of eligible `Open` unassigned tickets, withholding private `description`, `findings`, `verifiedDiagnosisId`, and technical history until claimed.
  - Add `POST /api/v1/tickets/{id}/claim` for `Technician` on `Open` unassigned tickets only, requiring `If-Match` and `Idempotency-Key`. Concurrent dual claims resolve to a single winner; assigned tickets cannot be taken over via `claim`. `Supervisor` retains full `assign` authority.
- **WFA-08 (Approved amendment) — Five canonical states preserved, optional pending reason, and Supervisor handover:**
  - Retain the exact five canonical ticket states (`Open`, `Assigned`, `InProgress`, `Resolved`, `Closed`); do not add a sixth status.
  - Add optional `PendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded`) and optional `PendingNote` via `POST /api/v1/tickets/{id}/pending` for the assigned `Technician` in `InProgress` (with `If-Match` and `Idempotency-Key`). Auto-cleared on `resolve`; never grants in-app purchase or management approval authority.
  - Allow `Supervisor` handover reassignment from `InProgress` → `Assigned` via `POST /api/v1/tickets/{id}/assign` (in addition to `Open` and `Assigned`), preserving audit attribution and requiring the receiving technician to start work explicitly.

### Authoritative contract references
- `specs/001-ticket-lifecycle/spec.md` and `specs/001-ticket-lifecycle/tasks.md`
- `specs/002-wpf-technician-workbench/spec.md`
- `docs/adr/0006-pilot-identity.md` and `docs/adr/0007-pilot-contract-freeze.md`
- `docs/api/compatibility-matrix.md`
