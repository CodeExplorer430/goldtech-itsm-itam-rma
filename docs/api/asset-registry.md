# Asset registry integration contract

Development pilot, pending human auth/schema review. JSON/HTTPS and authentication required for every route.

| Method/path | Input | Authorization |
|---|---|---|
| POST /api/v1/assets | description(1..200),specifications(0..10000),condition(1..100),location(1..200) | AssetAdmin |
| GET /api/v1/assets?limit=25&after=UUID | none | Scoped list; `{items,nextCursor}` |
| GET /api/v1/assets/{id} | none | AssetAdmin/Supervisor, current custodian or assigned Technician |
| GET /api/v1/assets/qr/{opaqueToken} | none | Same scope; unknown/unauthorized404 |
| GET /api/v1/assets/{id}/history | limit1..100,after eventId | Same scope; `{items,nextCursor}` |
| POST /api/v1/assets/{id}/custody | userId nullable,note(0..2000) | AssetAdmin |
| POST /api/v1/assets/{id}/technician-assignment | technicianId nullable,note(0..2000) | Supervisor |

Writes require Idempotency-Key (nonblank,max128); existing-record commands require quoted numeric If-Match. Responses include ETag; registration201,commands200. Detail has id,serviceTag,description,specifications,condition,location,custodianId,technicianId,version,createdAt. `qrToken` is present only for AssetAdmin and never grants authorization. History contains action, actorId, previousUserId,newUserId,note,at,version. Immutable rows provide operational evidence, not forged signatures or cryptographic attestations.

Tag allocation is server-only, sequential, unique and may have gaps. QR tokens contain64 hexadecimal characters from32 random bytes. No bulk migration, inventory stock, purchasing, off-line synchronization or customer-product tracking is implemented.
