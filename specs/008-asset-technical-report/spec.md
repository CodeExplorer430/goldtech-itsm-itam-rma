# SPEC-008 — Authoritative bounded asset technical report data

Status: user-authorized development slice (2026-11-03), stacked after registry/technical history. No new permissions or schema. Not client operational, printing, production or human risk acceptance.

GET /api/v1/assets/{id}/technical-report returns JSON from one read-only PostgreSQL RepeatableRead snapshot. Same scoped asset visibility as detail: AssetAdmin/Supervisor, current custodian, assigned Technician. A UUID/QR alone never grants access. SourceAssetVersion and ETag identify the snapshot's asset version; generatedAt is report-generation time, not a claimed service event.

Asset identity/specifications/condition/location/custody and technician assignment come from persisted records. Current components, inspection observations and immutable component repair activities are separately bounded pages. Query limit defaults25, range1..100; componentAfter UUID, inspectionAfter/changeAfter nonnegative numeric IDs. Each section returns items/nextCursor. Coverage explicitly states bounded_snapshot_page; no report claims comprehensive history. Separate page requests can observe newer state; supply If-Match with the original report ETag to reject a changed source with412.

TechnicianSignature, requesterSignature and approval are empty strings. Approval/signature collection remains outside the app. No PDF, signature forgery, warranty outcome, AI narrative generation, inferred diagnosis/condition or ticket resolution is introduced. Inspection conditionObserved stays separate from authoritative asset condition.

Acceptance: unrelated/anonymous denied without data; persisted identity/component/history preserved; all signature/approval fields blank; limits/after validated and nextCursor indicates truncation; stale If-Match412; observation never changes reported authoritative condition. A deterministic concurrent-write probe pauses after the first asset SELECT, commits a new inspection/version through the real API, resumes reporting and proves old asset version plus old inspection snapshot are returned together (not mixed states).

## Traceability

| Requirement | Regression |
|---|---|
| RP-01 Persisted values, blank physical fields, explicit per-section bounds/cursors | ReportContainsPersistedValuesBlankPhysicalFieldsAndExplicitBoundedPages |
| RP-02 Same resource scope, input limits and source version precondition | ReportEnforcesResourceScopeInputBoundsAndSourceVersion |
| RP-03 Consistent old-version/old-history snapshot during concurrent valid write | ReportSnapshotDoesNotMixOldVersionWithConcurrentNewInspection |
