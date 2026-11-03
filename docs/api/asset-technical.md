# Asset technical contract

Development pilot extension to asset-registry.md; not operational approval. Assigned Technician writes; resource-scoped authenticated reads. No direct DB/model access.

| Route | Input/result |
|---|---|
| POST /api/v1/assets/{id}/inspections | `{observation,conditionObserved}` → updated AssetView/ETag |
| GET /api/v1/assets/{id}/inspections | `{items,nextCursor}`; after numericId,limit25,max100 |
| POST /api/v1/assets/{id}/component-changes | `{removedInstallationId?,installedComponentId?,newComponent?:{category,serialNumber?},slot?,notes}` → updated AssetView/ETag |
| GET /api/v1/assets/{id}/components | current installations with component metadata, UUIDcursor/limit |
| GET /api/v1/assets/{id}/component-changes | immutable repair/change records, numericcursor/limit |

All POST require Idempotency-Key and If-Match. Notes1..2000, category1..100, serial0..200, slot1..100 when installing; observation1..4000,conditionObserved1..100. Existing component IDs identify physical components across moves; serials are descriptive and not silently treated as globally unique. Do not re-register a known component to bypass identity. A new UUID is allocated only when newComponent is supplied. Removal uses installation UUID, not component UUID; only an active installation on this asset may be removed.

Errors:400 invalid technical input,403 technician_required,404 inaccessible asset/unknown installation or component,409 occupied_slot/component_already_installed or invalid change,412 stale_version,428 precondition_required. No partial operation/audit is committed on error. Current asset condition is not inferred from an inspection. Physical approvals/purchasing remain external.

An existing component can be reused only when its installation history belongs to an asset in the caller's current read scope. A UUID alone does not disclose unrelated component metadata. Concurrent uniqueness violations return409 `unique_conflict`; no partial state is retained. Slots are trimmed and normalized uppercase. Numeric history cursors order server-generated event IDs, not client timestamps.

Runtime database privilege review: grant the app SELECT/INSERT on AssetInspections, AssetComponents and ComponentChanges; SELECT/INSERT/UPDATE on ComponentInstallations (removal closes an existing installation); existing registry grants cover asset version updates and history/retry insertion. No runtime DELETE/TRUNCATE/DDL/trigger-disable or owner membership is required. Migration operator is separate. These are required deployment controls, not a claim that production roles have been configured or verified.
