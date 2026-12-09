# Frozen RMA narrative drafting integration

This contract is a development composition of the focused RMA and AI modules. It is not merged into main or approved for production use.

POST `/api/v1/ai/document-drafts` accepts `recordKind: "product_service_case"` only with `task: "draft_report_narrative"`, a case UUID and `sourceVersion`. `sourceText` may be omitted and is ignored for persisted reports. With an external provider the request also needs `externalProcessingConsent: true` (SPEC-006). Omitting `recordKind` preserves the existing ticket contract.

```json
{"task":"draft_report_narrative","recordKind":"product_service_case","recordId":"d22ef292-075b-434a-97a1-8b7f3314ab14","sourceVersion":1,"language":"taglish"}
```

Only the enabled assigned Technician may generate an RMA narrative. Missing or inaccessible cases return 404 before version validation. Missing version returns 428; stale version returns 412; persisted context exceeding 4000 characters returns 413. Invalid task/kind returns 400; missing record context returns 403. Denied requests never invoke inference.

The backend reads one repeatable-read snapshot of the persisted issue, findings, evidence and disposition. Known customer references, model/serial identifiers, case references and external approval/recipient references are redacted if repeated in the narrative. Typed report facts remain outside inference. This is targeted minimization, not a general PII detector; operators must use authorized minimized source records. A model response contains only a proposed narrative and the source version, never replacement identity, release status, timestamps, signatures or warranty decisions.

Generation performs no authoritative writes. Explicit human review and an ordinary authorized, concurrency-checked save remain required. Model failures retain the existing 502/503/504 errors and do not block ordinary service report or release operations. No native or browser UI acceptance is claimed.

Tests cover source minimization, caller-text exclusion, role/assignment/version denial before inference, disabled accounts, oversized persisted context, model outage and a deterministic concurrent case/product/release-fact update. The race probe verifies that redaction uses the old product facts with the old case narrative, preventing a mixed snapshot from disclosing an old serial/model value.
