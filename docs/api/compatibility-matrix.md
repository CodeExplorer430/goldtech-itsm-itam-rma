# Pilot API compatibility matrix — 2026-11-02

This is the backend-owned integration baseline for the user-approved academic pilot. It does not confirm client implementation or Goldtech operational acceptance. Consume the committed OpenAPI version from the reviewed backend PR; coordinate contract changes before updating generated clients.

| Concern | Canonical API contract | Client adaptation / compatibility |
|---|---|---|
| Status | Open, Assigned, InProgress, Resolved, Closed | Map legacy Submitted → Open; New is a display label only if explicitly mapped to Open. Send canonical values only. |
| Source | Web, Phone, Viber, WalkIn, VoIP | Map EmployeePortal → Web; do not invent aliases or claim automated Viber/VoIP integration. |
| Roles | Requester, Technician, Supervisor ticket policies | AssetAdmin grants no ticket intake/technician/supervisor privilege. Client application identity is not a role. |
| Manual intake | Technician/Supervisor, existing enabled requester; server sets reportedBy | Creation returns a receipt, without read access or assignment authority. Receipt retries require current intake permission. |
| Read scope | Own tickets, assigned Technician tickets, Supervisor queue | Preserve 404 for inaccessible records; do not broaden the queue after manual intake. |
| Assignment | Supervisor, Open/Assigned only | Technician intake does not imply assignment permission. |
| Findings | POST `/api/v1/tickets/{id}/findings` with `{text}` | Assigned Technician, InProgress, current ETag and retry key. Saving findings clears active diagnosis verification; save a fresh diagnosis afterward. |
| Diagnosis | POST `/api/v1/tickets/{id}/diagnosis` with `{diagnosis,evidence}` | Assigned Technician saves a current-cycle verified revision; retain uncertainty and actual evidence. |
| Saved diagnosis read | GET `/api/v1/tickets/{id}/diagnosis`; 200 typed `{id,ticketId,workCycle,verifiedBy,text,evidence,at}`, 204 absent, 403 requester-only, 404 inaccessible; ticket ETag | Use for WPF display; no parsing nested history JSON and no broader ticket visibility. |
| Resolution | Existing POST `/resolve` with `{text}` | Existing body remains valid, but 409 `diagnosis_required` requires saving current-cycle diagnosis first. Refresh ETag afterward. |
| Reopen | Resolved → Assigned, same Technician | WorkCycle increments, VerifiedDiagnosisId clears, historical diagnoses remain; start and diagnose again before resolution. |
| Ticket response | Adds `findings`, `workCycle`, `verifiedDiagnosisId` | Tolerate additive fields; use current verification link/cycle rather than searching old narrative text. |
| Browser sessions | Same-origin HTTPS cookie, Origin on login, CSRF on mutations | Use the documented HTTPS Vite proxy or an approved same-origin host. Never disable TLS validation. |
| Native sessions | Opaque bearer token, fixed expiry and revocation | Secure storage; token is not a JWT; reauthenticate on expiry. |
| Writes | Quoted numeric ETag + Idempotency-Key | Retry original request with original ETag/key; changed ETag/body requires a new command/key after reconciliation. |

No client source files are changed by this baseline. Web owns employee/manual intake and requester history; WPF owns technician findings, verified diagnosis and resolution. Android does not gain ticket technical-write scope from this change. AI remains human-reviewed drafting only and cannot save verified diagnosis or trigger resolution autonomously.
