# Product service / RMA integration contract

User-approved academic pilot; operational client acceptance and human auth/schema merge review are pending. See SPEC-008 and generated `openapi-v1.json`. These APIs do not use InternalAsset identifiers or generate warranty decisions.

Base `/api/v1/product-service-cases`, authenticated HTTPS. ServiceStaff sees service cases, registers intake and releases assessed cases. Supervisor sees service cases and assigns enabled Technicians. Technician sees only assigned service cases, starts assessment, saves human findings/evidence and completes assessment. Requester receives404 for object reads and403 for intake. Platform identity is not permission; clients cannot elevate through hidden controls or role parameters.

| Method | Path | Request / behavior |
|---|---|---|
| POST | base | `{customerReference,model,serialNumber,reportedIssue,intakeCondition}` →201 CaseDto |
| GET | base | `after=0&limit=25` →CasePage, oldest Number first; maximum100 |
| GET | `/{id}` | CaseDto plus ETag; inaccessible404 |
| GET | `/{id}/history` | `after=0&limit=25` →immutable event page; maximum100 |
| GET | `/{id}/report` | `{record,physicalSignature:"",approvalSignature:"",isDraft}` from persisted source; JSON data, not PDF or electronic approval |
| POST | `/{id}/assign` | `{technicianId}` →Received/Assigned to Assigned; Supervisor only |
| POST | `/{id}/start` | `{}` →Assigned to Assessing; assigned Technician only |
| POST | `/{id}/assessment` | `{findings,disposition,evidence}` saves draft while Assessing; previous revisions remain in events |
| POST | `/{id}/complete` | `{}` →Assessing to Assessed; saved findings/disposition/evidence required |
| POST | `/{id}/release` | `{recipientReference,externalApprovalReference}` →Assessed to Released; ServiceStaff only |

CaseDto is `{case,product,rma}`. Case includes UUID, server Number, ProductId, authenticated IntakeBy, ReceivedAt, TechnicianId, Status, immutable ReportedIssue/IntakeCondition, latest Findings/Disposition/Evidence, Version. Product includes UUID, customer reference/model/serial. RMA record has its own UUID, CaseId, unique server `GT-RMA-000001` reference and nullable recorded release references/actor/time. Sequence allocation is unique but gaps are permitted. Repeated reported serial/model does not assert that two external products are identical.

All writes require a nonblank Idempotency-Key≤128, scoped to actor+operation including case UUID, valid24h. Retry exact body and original ETag after an uncertain outcome; changed request/precondition with the same key returns409. Existing-record commands require a quoted numeric If-Match. Missing428; stale412; invalid lifecycle409; invalid text/technician400; disallowed visible action403. Each command commits case/product/RMA, version, event and retry record atomically. Technical/administrative commands remain separate permissions. Closed assessment data cannot be edited after completion; release is final in this slice, with no cancellation/reopening route.

Bounds: customer/recipient/external-reference, model and serial200; issue/intake condition/findings/evidence10000; disposition200. Required text must be nonblank. Error codes include `service_staff_required`, `supervisor_required`, `assigned_technician_required`, `invalid_intake`, `invalid_assessment`, `invalid_command`, `invalid_technician`, `external_reference_required`, `assessment_required`, and existing concurrency/idempotency codes. Errors use correlated Problem Details. Original records are not replaced by AI or inferred repairs. External references record a human-supplied paper authorization; the application neither grants nor verifies its legal validity.

Migration adds a dedicated sequence and four tables with references, unique reference/number indexes and UPDATE/DELETE rejection on ProductServiceEvents. The runtime must use reviewed non-owner DB privileges; triggers are not a superuser/DDL/TRUNCATE defense. Down-migration drops service data and is not an automatic rollback. Back up and restore into a separate database before any real pilot schema change. No production deployment or full restore acceptance is claimed.

Read endpoints use a repeatable-read database snapshot so case status, product identity, RMA release details and the history page cannot combine values from different concurrent commits. This is response consistency, not a lock on later user edits; clients still need the returned version for writes.

## Backend-only AI composition seam (declaration only)

`IRmaNarrativeContextReader` declares a future backend reader; this PR does not register or implement it, add AI routes, or claim RMA model integration. The composition owner will wire it after reconciling the module migrations and AI contract. Existing ticket drafting remains distinct; a case UUID must never be guessed as a ticket UUID. A separately reviewed record-kind discriminator is required before the shared draft endpoint routes to this reader.

The reader receives authenticated `ClaimsPrincipal`, case UUID and expected source version. It must authorize an enabled assigned Technician against persisted assignment before returning data. Inaccessible or missing case →NotFound (HTTP404), absent version →VersionRequired (428), stale version →StaleVersion (412), combined minimized narrative exceeding the draft endpoint's4000-character bound →ContextTooLarge (413); these failures return no context and never invoke inference. Ready returns the current Version and original persisted reported issue/findings/evidence/recommendation, read under one repeatable-read snapshot. Customer/recipient/external-approval references and actor identity must be excluded. Locked product identity, reference, date and case status remain typed application-only report facts, outside the model prompt and generated narrative.

The eventual adapter must apply the existing credentials/injection/fidelity validators to the persisted narrative before inference. Model output is reviewable narrative only, never release approval, warranty outcome, repair status, identifiers or signatures. Acceptance still uses ordinary authorized/versioned APIs and retains originals. Cancellation is request-scoped; reader/model outage cannot block ordinary assessment/report/release operations. Required composition tests: unauthorized lookup never reaches model; stale/absent version and oversized context fail without model call; concurrent release cannot mix snapshots; output cannot modify LockedFacts. The interface alone provides no behavioral security guarantee; implementation and negative tests remain the composition owner's obligation.
