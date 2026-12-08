# SPEC-007 — Assigned field observations and component repair history

Status: development proposal within user-approved asset technical scope; not client operational acceptance. Stacked on SPEC-006 registry; human authorization/schema risk acceptance required before merge. No client paths edited.

Only the asset's assigned Technician may append technical observations or component changes. AssetAdmin controls registration/custody, Supervisor controls technical assignment, and neither role alone permits technician work. All reads reuse scoped asset visibility; QR never grants writes.

POST assets/{id}/inspections `{observation,conditionObserved}` appends observed facts. It does not infer diagnosis, silently change authoritative asset condition or resolve any ticket. Observation max4000, observed condition1..100. GET inspections is bounded id-cursor paging.

POST assets/{id}/component-changes atomically removes an active installation and/or installs a component. Input `{removedInstallationId?, installedComponentId?, newComponent?:{category,serialNumber?},slot?,notes}`. Exactly one installedComponentId or newComponent may be supplied for an installation. At least removal or installation is required. New physical component registration allocates a server UUID; serial text is descriptive, not assumed globally unique. Technicians must reuse that authoritative componentId for later moves, never fabricate a second identity for a known part. The system cannot prove physical identity from an unvalidated serial-number convention.

A component UUID may have at most one active installation globally. An asset slot may have at most one active component. Installation history preserves prior asset/slot/actor/time; removal fills removal actor/time once. A component change is an immutable repair-activity record linking the removed/installed installation IDs, asset, actor, narrative and timestamp. Removal/install, repair activity, asset version, audit and retry response commit together. No stock reservation, purchasing, external RMA, asset custody transfer or warranty decision is implied.

GET components returns current installations; GET component-changes exposes immutable history, both paginated. Existing ETag/If-Match, 24hour retry keys, transaction rollback and correlation/error conventions apply. Technical commands always recheck current assigned role before replay; lost assignment does not grant retained write receipt visibility.

Acceptance: assigned technician appends observation; unrelated user404 and other roles403; stale writes412 without rows; original condition unchanged. Replacement preserves removed part, current installed part and repair actor/history. Invalid removal/wrongasset rejected; failure installing into occupied slot rolls back removal and audit. Same component cannot be active twice even with concurrent assignments. Same retry produces one observation/change; altered payload conflicts. Server-issued component UUIDs and descriptive serial distinction are explicit in fixtures and reports.

## Traceability

| Requirement | Regression evidence |
|---|---|
| AT-01 Scoped immutable observations, no diagnosis/status inference | InspectionsAreScopedImmutableAndDoNotInferAuthoritativeCondition |
| AT-02 Preserved installation/removal and repair actor/history | ReplacementRetainsOldComponentAndAttributedRepairHistory |
| AT-03 Validation/concurrency/active-slot protection | InvalidChangesLeaveCurrentInstallationsAndAssetVersionIntact |
| AT-04 Single active component identity globally; idempotency and source scope | ComponentIdentityCannotBeInstalledInTwoAssetsAndRetryDoesNotDuplicate |
| AT-05 Atomic failure rollback, including audit failure after removal flush | AuditFailureRollsBackRemovalReplacementAndRepairActivity |
