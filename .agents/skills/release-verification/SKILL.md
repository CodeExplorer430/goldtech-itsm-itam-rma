---
name: release-verification
description: Perform reproducible review of a completed change
---

# release-verification

## Trigger
Use when a human or agent requests: perform reproducible review of a completed change.

## Inputs
Active spec, related ADRs, changed paths, current Git state and assigned owner.

## Procedure
Inspect git diff/state. Read spec, run applicable verify scopes on actual platform, inspect warnings and logs, test authorization and negative cases, document real commands, secrets scan and cleanup; report unexecuted checks as blocked, not passed.

## Output
Short findings, exact changed paths, verification commands/results, unresolved risks and next review gate.

## Failure handling
If sources are missing, permission is unclear, or a high-risk conflict cannot be resolved, flag a blocker and preserve existing behavior rather than guessing.
