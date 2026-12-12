# API integration contract — academic pilot v1

**Status:** User-approved development behavior; implementation and verification evidence must be checked in the active PR. This document does not claim client acceptance or cross-platform completion. OpenAPI generated from the API is the machine-readable contract; compare generated output in CI before releasing changes to client owners.

Base path `/api/v1`; JSON over authenticated HTTPS. UUIDs identify resources; timestamps are UTC. Web owns intake/history; WPF owns technician work; the API owns permissions and transitions. Client identity is not authorization. Flutter has no write responsibility in this slice. Never connect clients to PostgreSQL.

## Identity/session contract

| Method and route | Behavior |
|---|---|
| `POST /api/v1/auth/login` | `{username,password,useCookies}`; fixed eight-hour web cookie or revocable opaque native token |
| `GET /api/v1/auth/csrf` | Obtain anti-forgery token for browser requests |
| `GET /api/v1/auth/me` | Current authenticated identity and pilot roles |
| `POST /api/v1/auth/logout` | Revoke current session; expire browser cookie |

No public registration or role administration exists. Accounts are provisioned by an operator. Cookie login requires an `Origin` header exactly matching the API scheme and host. Successful cookie login sets `__Host-Goldtech` (Secure, HttpOnly, SameSite=Strict, Path=/) and returns `{expiresAt}`. Then retrieve `/auth/csrf` with that authenticated cookie; its `{token}` response and anti-forgery cookie are required for subsequent mutations through `X-CSRF-TOKEN`. Sign-in itself needs no anti-forgery token, so a browser still holding an expired or revoked cookie can sign in again; the `Origin` rule still applies. Once the new credentials are verified, a cookie sign-in also revokes the session named by any incoming `__Host-Goldtech` cookie (recorded as that account's logout); a failed attempt and a bearer sign-in revoke nothing. Browser integration uses same-origin HTTPS. Native login returns `{accessToken,tokenType:"Bearer",expiresAt}`. Native clients send `Authorization: Bearer <opaque-token>`, store tokens using platform-protected storage and log in again on expiry. Logout, expiry, disabled accounts and password/security-stamp changes invalidate session access. Account lockout does not: it blocks new sign-ins until it expires, because anyone who knows a username can trigger it. `/auth/me` returns `{id,roles}`; logout returns 204. Login is limited to ten attempts per minute per remote address and Identity locks accounts out of new sign-ins for five minutes after five failed password checks. Password checks for one username run one at a time, so simultaneous guesses are all counted. Unknown, disabled and locked accounts receive the same 401 and the same password-hashing work as a wrong password. Username is nonblank and at most 256 characters; password input is nonempty and at most 1,024. Do not log credentials or tokens.

## Ticket operations

| Method and route | Actor and behavior |
|---|---|
| `POST /api/v1/tickets` | Requester creates own ticket; Technician or Supervisor may record manual intake for another existing enabled requester |
| `GET /api/v1/tickets` | Resource-scoped, bounded paginated queue/history |
| `GET /api/v1/tickets/{id}` | Owner, assigned technician or supervisor; returns current ETag |
| `GET /api/v1/tickets/{id}/history` | Requester-safe history for owners; full history for assigned technicians and supervisors |
| `POST /api/v1/tickets/{id}/assign` | Supervisor assigns eligible technician in Open or Assigned |
| `POST /api/v1/tickets/{id}/start` | Assigned technician: Assigned → InProgress |
| `POST /api/v1/tickets/{id}/worklogs` | Assigned technician appends technical text |
| `POST /api/v1/tickets/{id}/findings` | Assigned Technician in InProgress records findings with `{text}` |
| `GET /api/v1/tickets/{id}/diagnosis` | Assigned technician or supervisor; current typed diagnosis or 204; ticket ETag |
| `POST /api/v1/tickets/{id}/diagnosis` | Assigned Technician in InProgress saves a verified diagnosis revision with `{diagnosis,evidence}` |
| `POST /api/v1/tickets/{id}/resolve` | Assigned technician: InProgress → Resolved; narrative and saved current-cycle verified diagnosis required |
| `POST /api/v1/tickets/{id}/close` | Requester owner: Resolved → Closed |
| `POST /api/v1/tickets/{id}/reopen` | Requester owner: Resolved → Assigned; technician retained |

Creation accepts nonblank `title` (at most 200 characters), nonblank `description` (at most 10,000), `sourceChannel` (default `Web`; allowed `Web`, `Phone`, `Viber`, `WalkIn`, `VoIP`), and optional `requesterId` for authorized manual intake. Non-Web channels or a different requester require Technician or Supervisor and an existing enabled requester. AssetAdmin grants no such privilege. Manual intake returns the creation receipt without extending ticket visibility or assignment scope; a reporter may retry the original creation receipt only while still authorized for manual intake. The API derives `reportedBy` from authentication. Assignment accepts `technicianId`; work-log and resolution commands accept nonblank `text` (at most 10,000). Findings accepts `{text}`; diagnosis accepts `{diagnosis,evidence}` (both nonblank, each at most 10,000 characters) and saves an attributed historical revision rather than inferring diagnosis from other text. Start, close and reopen accept `{}`. Work logs are permitted only in InProgress.

Create returns 201; other successful ticket commands return 200. Both return a ticket and its current ETag. Ticket shape is `{id,requesterId,reportedBy,technicianId,title,description,sourceChannel,status,version,createdAt,findings,workCycle,verifiedDiagnosisId}`; title is trimmed, description preserved. Detail returns the same shape and ETag. History returns `{items:[event],nextCursor:number|null}` with events shaped `{id,ticketId,actorId,action,text,at}` ordered by increasing event ID. Consult generated OpenAPI for the machine-readable contract. Original descriptions and append-only work logs/history are retained; no generic status setter, deletion or AI-triggered mutation exists.

Ticket lists, details, command receipts and replayed receipts preserve the same shape. For a requester-only view, `findings` is empty and `verifiedDiagnosisId` is null. The history includes intake, assignment, start, resolution, close and reopen. Assignment and start text is null. Work logs, findings, diagnoses and future internal events are filtered before pagination. Requesters can read their own accepted ticket-description originals through `GET /api/v1/tickets/{id}/draft-origins`. Only assigned technicians and supervisors can see technical originals. Existing audit and draft records are preserved. Review resolution text as requester-visible content.


## Diagnosis and work-cycle invariant

Findings and diagnosis are separate operations. Both require assigned Technician ownership, InProgress status, the current `If-Match` and `Idempotency-Key`. Saving findings clears the active verification link so an earlier diagnosis cannot silently certify changed findings. A saved diagnosis explicitly includes `diagnosis` and `evidence` and retains its revision and author. A free-text finding, work log, AI suggestion or resolution narrative is not verified diagnosis.

`GET /api/v1/tickets/{id}/diagnosis` returns 200 with the current saved diagnosis `{id,ticketId,workCycle,verifiedBy,text,evidence,at}`, 204 when no current diagnosis exists, 403 `technical_history_forbidden` for requester-only access to a visible ticket, or 404 when the ticket is inaccessible. Its ETag is the ticket version, not a separate diagnosis version. WPF can display the saved diagnosis without parsing nested history text JSON.

Resolution keeps the established `{text}` request body. It returns 409 `diagnosis_required` when no saved verified diagnosis belongs to the current `workCycle`; clients must retrieve the updated ticket after saving diagnosis and use its new ETag when resolving. `workCycle` starts at 1. Reopening increments `workCycle` and clears `verifiedDiagnosisId`; prior diagnosis revisions remain history and cannot satisfy the new cycle. The API never invents completed tests, repairs or diagnoses.

See [the compatibility matrix](compatibility-matrix.md) and [ADR-0007](../adr/0007-pilot-contract-freeze.md) before changing client status/source mappings or consuming the new gate.

## Pagination

`GET /api/v1/tickets?limit=25&cursor=...` returns `{items:[ticket],nextCursor:string|null}`. Default limit is 25; valid range is 1–100. Ordering is creation timestamp descending, then UUID ascending. Treat cursors as opaque and URL-encode them. The implementation encodes UTF-8 `timestamp-in-O-format|Guid` as Base64; cursors select records after that composite position. Invalid limits/cursors return 400. No total count or stable snapshot across concurrent inserts is promised.

History uses `GET /api/v1/tickets/{id}/history?after=0&limit=25`: `after` defaults to zero and must be nonnegative; limit defaults to 25 and must be 1–100. Pass the numeric `nextCursor` as the next request’s `after`. A null next cursor means no additional page was observed.

## Concurrency, retries and errors

Existing-ticket mutations require `If-Match` containing the quoted numeric version from the latest ticket ETag. Missing precondition returns 428, stale version 412, and invalid transition 409. Clients must retrieve the current record and ask the user to reconcile stale edits; never blindly overwrite.

Ticket commands require an `Idempotency-Key`. Keys must be nonblank and at most 128 characters. Keys are scoped by actor and operation (including ticket ID) and retained for 24 hours. Retry the same request with the same key after a network failure; an identical committed request replays its result without duplicate writes. Reusing a key with changed payload or a changed `If-Match` returns 409. Preserve the original ETag on retries of the original command. Ticket/version/history/audit/idempotency writes share one transaction. Login/logout security events commit alongside session creation/removal. Ticket audit and security-event records reject update/delete through both application checks and PostgreSQL immutability triggers.

Errors use Problem Details with a stable machine-readable code and correlation identifier. Unauthenticated requests return 401; inaccessible ticket IDs return 404; forbidden actions on visible resources return 403. Validation errors return 400. Ticket codes are `invalid_page`, `invalid_cursor`, `invalid_ticket`, `invalid_requester`, `invalid_text`, `invalid_diagnosis`, `verification_status_required`, `invalid_technician`, `idempotency_key_required` (400); `manual_intake_forbidden`, `assignment_forbidden`, `technician_required`, `requester_required`, `technical_history_forbidden` (403); `not_found` (404); `invalid_transition`, `diagnosis_required`, `idempotency_mismatch`, `conflict` (409); `stale_version` (412); and `precondition_required` (428). Generic framework/authentication errors use `http_<status>` as code; cookie anti-forgery failures return 400. Every response carries `X-Correlation-ID`; Problem Details includes `correlationId`. Clients must not parse human error text. Never include confidential record contents or infrastructure details in errors.

## Health and future slices

`GET /health/live` reports process availability; `GET /health/ready` checks PostgreSQL connectivity/schema readiness. These are operational probes, not authorization or cross-platform acceptance evidence.

Assets/QR/inspections, component repair, customer-product RMA and `/api/v1/ai/document-drafts` remain subsequent slices. They require reviewed specifications/contracts before client implementation. AI is human-reviewed drafting only; it cannot write authoritative state. No endpoint listed as future is claimed implemented.

All provisioned pilot roles may self-report tickets as employees. Technician or Supervisor permission is required for reporting on behalf of another existing enabled user or using a manual source channel; neither intake nor AssetAdmin grants additional read/assignment scope. Assignment audit text is structured JSON retaining previousTechnicianId, technicianId and optional note. HTTP requests to /api paths are rejected; trusted HTTPS proxy configuration requires separate review. The public Render staging mode instead requires the configured `Host` and `X-Forwarded-Proto: https`, trusts no client address, answers other requests with 421 (`/health/*` needs only the `Host`), and replaces the per-address login limit with one window of 30 attempts per minute shared by all clients. See [Public Render ingress](../security/render-ingress.md).

## AI drafting: where text is processed, and consent

Ask `GET /api/v1/ai/capabilities` before offering to send text. It returns `{"enabled":bool,"external":bool,"qualified":bool,"consentRequired":bool}` and nothing about the provider. `qualified` is `true` only when the reviewed `docs/ai/qualification-record.json` is accepted and matches the running provider, model, prompt, options and safety policy exactly; it is `false` otherwise and never because a provider answers. Provenance `qualification` is `"qualified"` or `"unqualified"` by the same rule. A client that cannot read it (old server, error, unexpected shape) must treat processing as external.

`POST /api/v1/ai/document-drafts` accepts `externalProcessingConsent`. Send `true` only when the user has just agreed that this text may leave for an external service. With an external provider and no consent the response is 403 `ai_consent_required` and nothing was sent to the provider. The field never enables a provider the server refuses. This supersedes the "subsequent slices" note above for the drafting route.

### Edit policy and provenance

`provenance.editPolicy` names the safety policy that checked a draft: `punctuation-v1` (the default; only editorial punctuation may change) or `bounded-v7` (grammar, spelling, readability, organization and simple natural workplace language may change while identifiers, quantities, dates, negation, uncertainty and outcomes must stay). It is chosen by server configuration (`Ai:EditPolicy`), never by the client, and it is absent when the server could not say. The field is optional and additive: clients must ignore a value they do not know. A `bounded-v7` check is heuristic and a pass is not a truthfulness or diagnosis certificate; every suggestion still needs human review. A rewrite that fails the check returns the existing `needs_clarification` with warning `fidelity_review_required`, and no reason code is returned. A server configured with an unknown `Ai:EditPolicy` answers 503 `ai_configuration` before any provider call. `GET /api/v1/ai/capabilities` is unchanged.

## Practical workflow amendment (2026-12-11)

Additive endpoints and fields added per ADR-0006, ADR-0007 and `docs/requirements/practical-workflow-alignment.md` while keeping the 5 canonical ticket states (`Open`, `Assigned`, `InProgress`, `Resolved`, `Closed`) and 5 source channels (`Web`, `Phone`, `Viber`, `WalkIn`, `VoIP`) intact:

- `GET /api/v1/directory/requesters?q=&limit=25` (`Technician` or `Supervisor`): enabled accounts matching optional substring on username or display name; returns minimal `{id,username,displayName}` only (bounded `limit` 1..25; never creates accounts).
- `GET /api/v1/directory/technicians?q=&limit=25` (`Supervisor`): enabled accounts holding `Technician` role as `{id,username,displayName}`.
- `POST /api/v1/tickets`: accepts optional trimmed `equipmentReference`, `location`, and `department` (each `<= 120` chars).
- `GET /api/v1/tickets/unassigned?limit=25&cursor=...` (`Technician` or `Supervisor`): keyset-paged minimized summaries (`id`, `title`, `sourceChannel`, `status`, `createdAt`, `version`, `equipmentReference`, `location`, `department`) for `Open` unassigned tickets only; withholds `description`, requester IDs, findings, notes, and history. `GET /api/v1/tickets/{id}` still returns `404` for unassigned tickets called by `Technician`.
- `POST /api/v1/tickets/{id}/claim` (`Technician`, `If-Match`, `Idempotency-Key`): atomically claims an `Open` unassigned ticket (`Open -> Assigned`); returns `404 not_found` without an ETag for nonexistent and inaccessible tickets; an authorized assignee or Supervisor/Technician can receive `409 already_assigned` for a visible ticket. Concurrent claim losers that lose visibility receive 404; a stale version on a still-eligible ticket returns 412.
- `POST /api/v1/tickets/{id}/diagnosis`: requires explicit `causeStatus` (`ConfirmedCause`, `CauseUnconfirmed`, `NotApplicable`) and `outcomeStatus` (`VerifiedResolved`, `WorkaroundApplied`, `NotReproduced`, `Unresolved`) with evidence. Omitted statuses return `400 verification_status_required` without a write; pre-existing matching receipts remain replayable under current access. Receipts created by the older four-field serializer cannot distinguish an omitted status from its former default, because that distinction was not stored; new receipts preserve it. Previously stored diagnoses without proven status provenance are displayed as `LegacyUnknown` without changing their original stored values. Technical-history diagnosis events are projected the same way; immutable audit rows remain unchanged. Unparseable diagnosis events are returned without their text rather than asserting unknown status as fact. `resolve` requires a fresh verification and an eligible outcome (`VerifiedResolved`, `WorkaroundApplied`, or `NotReproduced`).
- `POST /api/v1/tickets/{id}/pending` (assigned `Technician` in `InProgress`, `If-Match`, `Idempotency-Key`): sets or clears optional `pendingReason` (`WaitingForParts`, `WaitingForEmployee`, `WaitingForExternalApproval`, `WaitingForVendor`, `FurtherCheckingNeeded`, or `null`) and `pendingNote` (`<= 1000`, redacted from requester views and auto-cleared on `resolve`).
- `POST /api/v1/tickets/{id}/assign` (`Supervisor`): also permits handover reassignment from `InProgress` -> `Assigned`, clearing active `verifiedDiagnosisId` while preserving immutable `Diagnoses` and audit history.
