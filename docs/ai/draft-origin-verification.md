# Accepted draft origins — verification

This additive ordinary-save slice closes the NEW-unsaved-note source-retention gap independently of model generation. It does not claim a working model, RMA integration or UI acceptance. No generation endpoint writes or model-initiated state changes.

- Existing create/worklog clients may omit draftOrigin; serialization omits the new null field so their existing retry fingerprints remain byte-compatible. Test compares old DTO-shape serialization exactly.
- Supplied origin requires explicit reviewAccepted=true and bounded nonblank source. Stored immutable row retains actor/time, source, accepted text, operation and accepted ticket version in the existing mutation/audit/retry transaction. This flag is only the authenticated caller's assertion, not independent proof of review/model provenance.
- Scoped GET draft-origins uses sortable UUID cursor, bounded pages; unauthorized requester404. No extra read privilege. Original/accepted text never enters application logging.
- Additive AcceptedDraftOrigins migration creates table/FKs/immutability trigger; no historical origin backfill. Down removes retained origins and is not a production rollback recommendation.
- Local locked restore/build0warnings/errors;58tests passed0failed/skipped (23s), including explicit missing/false acceptance, source+accepted retrieval, actor/version, stale/forbidden rollback, idempotent replay count1, database UPDATE denial, legacy fingerprint and published OpenAPI comparison. EF upgrade test retains existing prior records/model consistency. Human schema/privacy review required before merge.

After merging the parent branch's smaller-model regression fixtures, final local gate:60passed0failed0skipped (13s), locked Release build0warnings/errors; no model/timeout policy changed. Formatting verification, dependency audit and diff checks pass.
