# Contract requests to the API owner (WPF workbench)

Status: **requested, not implemented**. The desktop client currently runs against a labelled in-memory MOCK. All paths are under `/api/v1`, JSON, Problem Details errors, `X-Correlation-Id` response header.

| # | Need | Proposed | Notes |
|---|---|---|---|
| 1 | Native-client auth/session | TBD (OIDC code+PKCE or API session) | No shared privileged credential; token expiry returns 401 |
| 2 | Technician queue | `GET /tickets?assignee=me&status=&priority=&q=&cursor=` | Server-side authorization and paging |
| 3 | Ticket detail | `GET /tickets/{id}` | `ETag`; includes reportedProblem (immutable), findings, verifiedDiagnosis, resolution, `allowedTransitions` |
| 4 | Work logs | `GET/POST /tickets/{id}/worklogs` | `Idempotency-Key`; author/time server-set |
| 5 | Findings / diagnosis | `PUT /tickets/{id}/findings`, `PUT /tickets/{id}/diagnosis` | `If-Match`; 409 on stale |
| 6 | Transitions | `POST /tickets/{id}/transitions` (or existing `/assign`, `/resolve`) | `If-Match`; server validates rules; resolve requires diagnosis + summary |
| 7 | History | `GET /tickets/{id}/history` | Actor-attributed audit entries |
| 8 | OpenAPI | Publish under `contracts/openapi` | So the client can be generated |

Also: root `global.json` pins `10.0.100` with `rollForward: latestPatch`, which fails with installed SDK 10.0.403. Suggest `latestFeature` or an updated pin.
