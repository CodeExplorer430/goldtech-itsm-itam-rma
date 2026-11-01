# SPEC-001 — Employee ticket to technician resolution

**Status:** Draft; implement only after business/role confirmation.

## Story

Employee submits a permitted ticket from web; authorized technician retrieves and documents technical work in WPF; requester sees the same resulting record through web.

## Explicit platform boundaries

Web creates and views; WPF assigns, diagnoses, updates, resolves; API enforces status transitions and record access. Flutter is not required in this slice.

## Proposed acceptance

- Assigned user may view ticket; unrelated requester may not.
- Invalid transitions and stale writes rejected without losing last committed state.
- Viber/phone/manual intake records `sourceChannel` and `reportedBy`, with no claim of automated Viber integration.
- Resolution cannot be silently inferred from AI draft text.
- Original ticket narrative and actor-attributed worklog history retrievable after edits.

## Blockers

Identity provider/session, support ticket status diagram, priority/SLA authority, authorized assignment groups and ticket data retention policy need approval. Use synthetic identifiers, no personal real records.
