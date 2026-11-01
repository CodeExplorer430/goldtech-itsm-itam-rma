---
name: spec-authoring
description: Create or revise a feature spec prior to nontrivial implementation
---

# spec-authoring

## Trigger
Use when a human or agent requests: create or revise a feature spec prior to nontrivial implementation.

## Inputs
Active spec, related ADRs, changed paths, current Git state and assigned owner.

## Procedure
Read project constitution and evidence register. Classify facts versus design. Identify actors, roles, assets versus customer products, state transitions, non-goals, acceptance scenarios, privacy and open blockers. Draft under specs/NNN-feature, request human review before coding.

## Output
Short findings, exact changed paths, verification commands/results, unresolved risks and next review gate.

## Failure handling
If sources are missing, permission is unclear, or a high-risk conflict cannot be resolved, flag a blocker and preserve existing behavior rather than guessing.
