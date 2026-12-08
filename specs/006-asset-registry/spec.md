# SPEC-006 — Authoritative internal asset registry

Status: user-approved development pilot policy (2026-11-02), not Goldtech operational acceptance. Human auth/schema review required before merge.

AssetAdmin alone registers Goldtech-owned equipment and records custody. Supervisor reads all assets and assigns technician work. A requester reads only equipment currently in their custody; a Technician reads only equipment explicitly assigned to them for technical work. No customer products enter this registry. Assignment is not physical approval, purchasing or handover authorization.

The backend allocates GT-AST-000001-style tags from a PostgreSQL sequence; gaps are valid and tags never reused. A random256-bit opaque QR token identifies an asset, but possession grants no access. Tokens are not user credentials and remain protected by normal resource checks.

POST /api/v1/assets takes description, specifications, condition, location. Client-provided tag/id/QR fields are rejected. AssetAdmin GET/list response contains QR token; ordinary detail is minimized. POST custody takes userId? (null clears), note; target must be enabled. POST technician-assignment takes technicianId?; only Supervisor. All writes require Idempotency-Key; updates require If-Match. Stale412/missing428/invalid400/forbidden403/inaccessible404/conflicting retry409 use existing ProblemDetails/correlation conventions.

Registration, custody/technical assignment, immutable actor-attributed history, version and retry result commit atomically. Current custody and technical assignment are separate. Reads are bounded (limit1..100, after UUID), QR lookup and history apply identical authorization. Prior custody holders lose read access after transfer. Replay checks current operation permissions and visibility before returning data.

Acceptance: unauthorized registration denied; generated tags/tokens unique; client tags rejected; unknown or unauthorized QR404; unrelated users cannot read/list/history; disabled custody or non-Technician assignment rejected; concurrent same-version writers yield exactly one commit; identical retries do not duplicate records/history; changed retry payload conflicts; custody preserves previous and new holder/actor/time; rollback preserves state; DB audit rejects UPDATE/DELETE. Inspections and component replacement follow a separate slice.

## Traceability

| Requirement | Contract | Regression evidence |
|---|---|---|
| AR-01 Server identity and privileged registration | POST assets | ServerAllocatesIdentityAndNeverGrantsAccessByQrPossession; RegistrationRetryIsAtomicAndTagUniquenessIsDatabaseEnforced |
| AR-02 Resource-scoped lookup/history and token minimization | GET detail/QR/list/history | CustodyPreservesHistoryAndRevokesPriorVisibility; SequenceAndQrAreUniqueAndPagingNeverLeaksUnrelatedAssets |
| AR-03 Custody and technical assignment separation | POST custody/technician-assignment | TechnicalAssignmentsRequireSupervisorAndValidTechnician |
| AR-04 Atomic retry/concurrency | All commands | StaleConcurrentCommandsHaveSingleCommitAndNoPartialHistory; RegistrationRetryIsAtomicAndTagUniquenessIsDatabaseEnforced |
| AR-05 Append-only operational history | AssetHistory | AssetAuditIsImmutableInPostgreSql |
