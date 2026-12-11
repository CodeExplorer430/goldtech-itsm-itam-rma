# SPEC-001 delivery checklist

- [x] Record user-approved pilot identity, roles and lifecycle defaults; distinguish client validation.
- [x] Describe actor/resource boundaries and acceptance scenarios.
- [x] Publish generated OpenAPI and synthetic request/response fixtures matching implementation.
- [x] Implement explicit PostgreSQL migrations, liveness and readiness.
- [x] Implement account provisioning, fixed-expiry sessions, CSRF and revocation.
- [x] Implement ticket creation, scoped retrieval and lifecycle commands.
- [x] Implement ETags, transactional idempotency, audit and original text preservation.
- [x] Run authorization, concurrency, retry, migration and failure tests against PostgreSQL.
- [x] Record Nov2 user-approved diagnosis invariant, canonical contract and manual-intake boundaries.
- [x] Implement findings, evidence-backed diagnosis revisions, work cycles and resolution gate (merged in PR #1 `fa27380`).
- [x] Verify legacy resolution fails without current-cycle diagnosis; verify reopen invalidation and historical retention (`tests/Goldtech.Api.Tests/DiagnosisTests.cs`).
- [x] Verify staging runtime database role cannot change schema or mutate immutable history (`tests/Goldtech.Api.Tests/RuntimePrivilegeTests.cs`, `docs/security/staging-runtime-grants.md`; production runtime role remains an operational gate).
- [x] Record exact build/test/security/CI evidence for the foundation and staging slices (`docs/testing/round3-integration-report.md`, `docs/testing/evidence-log.md`, `docs/testing/staging-sprint-evidence.md`).
- [ ] Obtain independent human technical review before auth/schema merge (PR #1 merged with owner pilot approval; independent human review remains open for auth/schema changes including the 2026-12-11 amendments).
- [x] Coordinate web/WPF typed contract consumption for the 2026-11-02 foundation contract without editing client-owned paths.
- [ ] Execute full cross-platform AC-01 and native Windows interactive acceptance with client owners; record evidence separately.

## Practical workflow realignment (2026-12-11)

- [ ] Implement optional intake context fields (`equipmentReference`, `location`, `department`) on `POST /api/v1/tickets` with an additive PostgreSQL migration preserving existing ticket rows.
- [ ] Implement scoped read-only directory lookups (`GET /api/v1/directory/requesters` for `Technician`/`Supervisor`; `GET /api/v1/directory/technicians` for `Supervisor`) returning enabled accounts only and never auto-creating accounts from free text.
- [ ] Implement additive `CauseStatus` (`ConfirmedCause`, `CauseUnconfirmed`, `NotApplicable`) and `OutcomeStatus` (`VerifiedResolved`, `WorkaroundApplied`, `NotReproduced`, `Unresolved`) on `Diagnosis` with mandatory current-cycle `Evidence`, updating the resolution gate to require `OutcomeStatus != Unresolved` (`409 diagnosis_required` when missing or `Unresolved`).
- [ ] Implement minimized eligible-unassigned queue (`GET /api/v1/tickets/unassigned`, withholding private `description`/findings/history pre-claim) and atomic `POST /api/v1/tickets/{id}/claim` (`Technician`, `Open` unassigned only, `If-Match` + `Idempotency-Key`, single concurrent winner, no takeover).
- [ ] Implement optional `PendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded`) and `PendingNote` via `POST /api/v1/tickets/{id}/pending` (retaining exact 5 canonical states, auto-cleared on `resolve`, no in-app approval authority) and Supervisor `InProgress → Assigned` handover via `POST /api/v1/tickets/{id}/assign`.
- [ ] Add PostgreSQL integration, migration-preservation, negative authorization, concurrency/race, and idempotency tests covering `AC-T10` through `AC-T13`; regenerate `docs/api/openapi-v1.json`, synthetic fixtures, and runtime grants if required.
- [ ] Coordinate Web (`/manual-intake` upgrade, duplicate guidance, 30–60s first-time usability exercise) and WPF (toolbar `"Record request (Web)"` shortcut, unassigned-queue claim, `CauseStatus`/`OutcomeStatus`, `PendingReason`/`PendingNote`, handover handling) adoption while keeping `ADR-0002` ownership intact.
- [ ] Record exact build/test/security/CI evidence and obtain independent human technical review before merging the 2026-12-11 auth/schema/contract changes.
