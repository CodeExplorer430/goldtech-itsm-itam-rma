# ADR-0007 — Freeze the pilot ticket contract and require saved diagnosis

**Date:** 2026-11-02
**Status:** User-approved development plan; client operational validation and independent technical review remain pending. No production authorization is implied.

## Context

Client integration requires a single authoritative vocabulary and explicit technical-work prerequisites. Free-text resolution and historic diagnoses must not silently substitute for a technician's verified diagnosis of the current work cycle. Historical UI vocabulary and module roles cannot expand backend permissions.

## Decision

Freeze `/api/v1` ticket statuses as Open, Assigned, InProgress, Resolved and Closed; source channels as Web, Phone, Viber, WalkIn and VoIP. Map legacy client labels Submitted → Open and EmployeePortal → Web at the client boundary; these are compatibility mappings, not additional stored canonical values. Generate and review OpenAPI/fixtures before owners consume contract revisions.

Permit Technician and Supervisor manual intake for an existing enabled requester while deriving reportedBy from authentication. Preserve requester-or-assigned-technician visibility and supervisor queue/assignment authority. Creating a ticket for another person grants no additional visibility. AssetAdmin grants no ticket privileges by itself.

Add findings `{text}` and diagnosis `{diagnosis,evidence}` commands for the assigned Technician in InProgress. Both use the established ETag/idempotency transaction contract. A diagnosis command saves an attributed verified revision with evidence and current WorkCycle; it cannot be inferred from findings, work logs, AI output or resolution text. Keep the legacy resolution body `{text}` but reject resolution with 409 `diagnosis_required` unless a saved verified diagnosis exists for that cycle.

Saving new findings clears active diagnosis verification. WorkCycle starts at 1. Reopening increments WorkCycle and clears VerifiedDiagnosisId, retaining prior revisions. A historical diagnosis is never automatically reverified for a new cycle. The ticket response adds Findings, WorkCycle and VerifiedDiagnosisId (JSON camelCase); client updates must account for the resolution gate as a behavior change, despite the additive response fields.

## Integration and review consequences

Coordinate changes through the committed compatibility matrix and reviewed OpenAPI; do not silently change API semantics while clients consume an earlier snapshot. Client owners implement UI/token/CSRF and vocabulary adaptations in their owned paths. Backend proof does not claim end-to-end client acceptance. Auth, schema and contract changes require independent human technical review before merge. Runtime uses a nonowner PostgreSQL login; migration/DDL credentials remain operator-only.
