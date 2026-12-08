# Contract status for the WPF workbench

Consumed contract: `docs/api/openapi-v1.json` as of backend commit `50c4a29` (PR #1, ADR-0006 identity, ADR-0007 freeze). PR #1 is **not merged** and
is awaiting human security review; the client may need updates if it changes. The desktop consumes the contract and adds no endpoints.

## Satisfied by the published contract
Native login/logout/me (opaque 8h bearer), paged `GET /tickets`, `GET /tickets/{id}` with ETag, `GET /tickets/{id}/history`, `POST start | worklogs |
findings | diagnosis | resolve` with `If-Match` + `Idempotency-Key`, `GET /tickets/{id}/diagnosis`, Problem Details with `code` + `correlationId`.

## Still requested (amendments for the API owner)
| # | Need | Why the desktop needs it |
|---|---|---|
| 1 | Capabilities / allowed actions on the ticket (e.g. `allowedActions`) | The client currently derives button availability from status, role and assignee; a server list avoids drift |
| 2 | Server-side `status` and text filters on `GET /tickets` | Today filters apply only to already-loaded pages |
| 3 | Display names for actor, requester and technician (or a user-lookup endpoint) | History and headers can only show short ids |
| 4 | Ticket priority and type, if the business confirms them | Present in the approved Stitch designs, absent from the contract |
| 5 | Read endpoints linking a ticket to its internal asset (service tag, specs, custody, history) | Asset and Repair workspace is the next work package |
| 6 | `GET /tickets/{id}/worklogs` (optional) | Work logs are currently derived from history entries with action `worklogs` |
| 7 | Cookie-less logout/expiry hint (`401` + code) | Distinguish expired vs revoked sessions in the message |

Environment: root `global.json` now pins `10.0.403` with `rollForward: disable` (PR #1); no local override is needed.
