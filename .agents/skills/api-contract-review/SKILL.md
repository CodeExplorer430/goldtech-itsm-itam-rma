---
name: api-contract-review
description: Review backend endpoints and DTO ownership before parallel frontend implementation
---

# api-contract-review

## Trigger
Use when a human or agent requests: review backend endpoints and dto ownership before parallel frontend implementation.

## Inputs
Active spec, related ADRs, changed paths, current Git state and assigned owner.

## Procedure
Read current spec, platform ownership and related ADRs. Review path/method, request/response, auth, resource scoping, status transitions, validation, conflict/idempotency and audit. Verify client apps cannot bypass API. Produce test cases and review notes; do not fabricate client approval.

## Output
Short findings, exact changed paths, verification commands/results, unresolved risks and next review gate.

## Failure handling
If sources are missing, permission is unclear, or a high-risk conflict cannot be resolved, flag a blocker and preserve existing behavior rather than guessing.
