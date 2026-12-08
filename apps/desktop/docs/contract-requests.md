# Contract status for the WPF workbench

Consumed contract: `docs/api/openapi-v1.json` blob `49033f9` (backend `383d2df`, same at `c7fcc7e`), pinned in `Goldtech.Desktop.Core.Tests/Contract/`.
These backend branches are **not merged**; `main` serves Identity and Tickets only. The desktop consumes the contract and adds no endpoints.

The newest composition, PR #44 `fac3e81` (blob `52801ba`), only adds nullable `DraftResponse.provenance`. The client ignores it and the
48 real-API tests pass against it (2026-12-08).

**Open decision (human):** `provenance.external` says whether the draft text went to an outside provider. SPEC-005 forbids any model or
telemetry display, so nothing is shown. Recommended: amend SPEC-005 to show an "external provider used" notice before the PR #44 providers are enabled.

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
| 5 | A ticket-to-internal-asset link on the ticket itself | The asset repair page looks assets up separately |
| 6 | `GET /tickets/{id}/worklogs` (optional) | Work logs are currently derived from history entries with action `worklogs` |
| 7 | Cookie-less logout/expiry hint (`401` + code) | Distinguish expired vs revoked sessions in the message |

Environment: root `global.json` now pins `10.0.403` with `rollForward: disable` (PR #1); no local override is needed.
