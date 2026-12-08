# Asset technical report JSON contract

GET `/api/v1/assets/{id}/technical-report?limit=25&componentAfter=UUID&inspectionAfter=0&changeAfter=0`.

Same authenticated asset read scope. JSON only. Response has `asset` (persisted id/serviceTag/description/specifications/condition/location/custodianId/technicianId), `sourceAssetVersion`, `generatedAt`, `coverage`, `currentComponents`, `inspections`, `componentChanges`, and `physicalFields` containing empty `technicianSignature`, `requesterSignature`, `approval` strings. No QR secret is included. Component/inspection/change pages each return `{items,nextCursor}` with the same bounds/order as their normal APIs.

`coverage.mode` is always `bounded_snapshot_page` and records limit/requested cursors. Never label these pages as complete lifecycle history. One RepeatableRead snapshot covers each response, not an unlimited cross-request export. Optional If-Match must equal the quoted source version; mismatch412 prevents combining pages after changed source data. Invalid limits/negative numeric cursors400; unknown/inaccessible404; unauthenticated401. Current ETag is returned. Inspect/history conditions are observations, not inferred authoritative condition or diagnosis. Physical approvals/signatures remain external. No PDF/UI rendering is provided.
