# SPEC-007 — Ordinary-save origin preservation

User-approved development slice, not client acceptance. Separate from read-only generation; security/schema review required before merge.

Extend normal ticket intake and worklog request DTOs with optional `draftOrigin:{sourceText,reviewAccepted:true}`. Source text must be nonblank, at most4000chars. The explicit flag is an authenticated caller assertion, not proof that UI review happened or that text came from a model. Missing/false flag rejects the entire save. Other ticket commands reject draftOrigin. Existing clients omitting it retain existing behavior.

When supplied, save an append-only origin row with ticket, actor, server timestamp, operation, source text, accepted text and resulting ticket version in the SAME transaction as ticket/worklog/history/retry result. No generation endpoint writes; model has no acceptance authority. Source is never silently overwritten. Normal resource permissions, ETags and idempotency still apply.

`GET /api/v1/tickets/{id}/draft-origins?limit=25 (optional UUID after cursor)` returns scoped sortable-ID rows and nextCursor. Limits1..100. Unknown/inaccessible404. No private source bodies in logs. No broad history export or new read privilege.

Tests: omitted origin backward compatible; explicit acceptance required; source+accepted retrieval preserved; denied actors cannot read origins; failed command/negative precondition leaves no origin; identical retry makes one row; database rejects update/delete. Additive migration preserves existing tickets and histories; no backfill invents origins for historical rows. Untrusted callers can assert origin text but cannot assert verified diagnosis, approvals or inference attestation through it.
