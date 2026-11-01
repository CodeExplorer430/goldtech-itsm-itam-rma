---
name: ai-draft-safety-review
description: Review changes to local AI documentation-assistance features
---

# ai-draft-safety-review

## Trigger
Use when a human or agent requests: review changes to local ai documentation-assistance features.

## Inputs
Active spec, related ADRs, changed paths, current Git state and assigned owner.

## Procedure
Check human review requirement, original text preservation, locked identifiers, uncertainty/negation, context minimization, prompt injection, inference isolation, schema validation and fallback. Use sanitized tests in tests/ai. Never allow model-initiated DB writes or autonomous diagnosis.

## Output
Short findings, exact changed paths, verification commands/results, unresolved risks and next review gate.

## Failure handling
If sources are missing, permission is unclear, or a high-risk conflict cannot be resolved, flag a blocker and preserve existing behavior rather than guessing.
