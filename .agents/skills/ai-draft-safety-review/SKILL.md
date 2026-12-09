---
name: ai-draft-safety-review
description: Review changes to AI documentation-assistance features (local, plus the approved hosted synthetic-only exception)
---

# ai-draft-safety-review

## Trigger
Use when a human or agent requests: review changes to AI documentation-assistance features. Scope is the local pilot plus the hosted synthetic-only exception approved by ADR-0008 (provider `groq`, synthetic academic Staging only).

## Inputs
Active spec, related ADRs, changed paths, current Git state and assigned owner.

## Procedure
Also check hosted gates (Ai:Enabled, Ai:AllowExternalSynthetic, Ai:SyntheticDataOnly, Staging, server-held key, per-request consent, no automatic fallback, fixed endpoint), the Ai:EditPolicy rules (bounded must-preserve list) and that `qualified` is true only with a matching active qualification record. Never treat a mock, reference baseline or LLM judge as human acceptance. Check human review requirement, original text preservation, locked identifiers, uncertainty/negation, context minimization, prompt injection, inference isolation, schema validation and fallback. Use sanitized tests in tests/ai. Never allow model-initiated DB writes or autonomous diagnosis.

## Output
Short findings, exact changed paths, verification commands/results, unresolved risks and next review gate.

## Failure handling
If sources are missing, permission is unclear, or a high-risk conflict cannot be resolved, flag a blocker and preserve existing behavior rather than guessing.
