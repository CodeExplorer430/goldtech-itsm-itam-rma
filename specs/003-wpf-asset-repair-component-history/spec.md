# SPEC-003 — WPF internal asset component history

**Status:** Implemented in the WPF client against the published asset contract of development candidate `383d2df` (draft PR #26, handoff in issue #5). The candidate is **unmerged and unapproved**: asset-registry, asset-technical and the technical report still need human security/schema review. **Evidence classification:** contract-checked adapter tests (pinned `openapi-383d2df.json`), view-model tests, and opt-in integration tests against the composed candidate API. Windows UI is `NATIVE_WINDOWS_UI_UNVERIFIED`.
**Owner:** TBD (assign a named human). Authoritative contract: `docs/api/asset-registry.md`, `docs/api/asset-technical.md`, `docs/api/asset-technical-report.md`; per-feature decisions in `apps/desktop/docs/contract-mapping.md`.

## Context, problem and goals
When hardware work is needed on a Goldtech-owned computer, the assigned technician must record which component was removed and which was installed, with the machine's component and asset history visible. WPF owns the technical record; Web owns asset registration, service tags, custody and assignment (ADR-0002); the field app owns inspections.
Goals: find the asset (scoped list, service tag or QR token), show its identity, installed components and append-only histories read-only, and record a component change through the backend as one auditable, concurrency-safe operation.

## Non-goals and boundary conditions
- No asset registration, service-tag issuance, custody transfer, technician assignment or inspection writing (Web and field app). No purchasing, supplier logistics, inventory or stock reuse (`installedComponentId` is not offered). No ERP synchronisation.
- **Internal assets are not customer products** (ADR-0003): the client addresses assets only through `InternalAssetId`; external product work is SPEC-004.
- The contract has **no repair record, no ticket-to-asset link, no verification field and no lookup-by-tag route**. The client does not invent them (see Decisions).
- No cryptographic ledger, Autopilot/Intune/TPM attestation, hardware telemetry or physical-bin routing (shown in Stitch D-T5 but unspecified; see `apps/desktop/docs/design-asset-repair.md`).
- No digital signatures; paper approvals stay outside the app. No AI in this spec (SPEC-005). The AssetAdmin-only QR token is never modelled, stored, logged or echoed.
- Hiding a control is not authorization; the API decides.

## Actors and resource-scope permissions (as the server enforces them)
Assigned Technician: reads and writes component changes (`POST .../component-changes`, 403 `technician_required` otherwise). A technician also sees assets in their custody read-only. Supervisor and AssetAdmin read everything but get 403 `technician_required` on technical writes. Any other technician gets 404. The client uses `technicianId == signed-in user` and the Technician role only to decide whether to show the form; the server's answer wins.

## Requirements
- FR-001 Entry points: "My assets" (`GET /assets`, UUID cursor, 50 per page, load more), service-tag lookup (bounded paging of the same list, client-side case-insensitive match; at most 20 pages of 100, then "not found in the first N" rather than a false absence), and QR lookup (a 64-hex input is routed to `GET /assets/qr/{token}`; the token is cleared from the box and never appears in a message or log).
- FR-002 Show asset identity (service tag, description, specifications, condition, location, custodian, assigned technician; ids shortened), installed components (`GET /assets/{id}/components`, installation id kept for removal), component changes (`/component-changes`), asset history (`/history`) and inspections (`/inspections`, read-only). Lists are read oldest-first with bounded paging (20 pages of 100); a list cut at the bound is flagged on screen.
- FR-003 The unit of work is the asset and its current ETag. There is no repair record: nothing is opened or created before a change. Reads happen asset first, lists second, so the ETag is never newer than the lists a decision was based on.
- FR-004 Record one component change: remove an active installation (picked from the installed list; sent as `removedInstallationId`), install a new component (`newComponent {category, serialNumber?}` plus `slot`), or both. Server limits: category and slot 1..100, serial 0..200, notes 1..2000.
- FR-005 Removal and installation are one request; the server commits both or neither.
- FR-006 The removed part's condition or reason and the technician's verification checks (check, observed result, evidence) are facts entered by the technician. They are folded, with the removed part and installed part lines, into the single `notes` field as a fixed labelled plain-text block. The exact text is previewed before commit with a character counter (limit 2000); an over-long note blocks submission. Nothing is pre-ticked or inferred.
- FR-007 History is append-only; each entry shows the server's actor and time. A component change record references installations by id; its notes are the readable record.
- FR-008 Same safety behaviour as SPEC-002: `If-Match` = the asset's quoted ETag (response header, else the quoted version), `Idempotency-Key` reused only for an identical retry of the same payload and ETag, duplicate-submit guard, 401/403/404/409/412/428 handling, unsaved input retained, cancellable latest-wins loads, sign-out reset.
- FR-009 Printable technical record: `GET /assets/{id}/technical-report` now exists (bounded JSON snapshot with blank physical signature fields). Not built in this slice (later work package).
- FR-010 Serial entry works with a keyboard-wedge scanner (a focused text field); no camera scanning in WPF.

## Business rules and state transitions
Slot occupancy, component uniqueness, installation ownership and assignment are server-defined. The client may show non-authoritative hints (category differs from the removed part; another part seems to occupy the slot) but never blocks or approves on its own. Slots are normalized (trim, upper case) by the server. Error handling by stable code: `occupied_slot`, `component_already_installed`, `unique_conflict` (409), `idempotency_mismatch` (409), `installation_not_found` (404), `stale_version` (412), `precondition_required` (428), `invalid_component_change` (400), `technician_required` (403, or 404 for an inaccessible asset).

## Acceptance criteria (Given / When / Then)
- AC-A Given an asset assigned to the technician, When it is opened by list, tag or QR token, Then identity, components and histories are shown and the change form is available.
- AC-B Given a valid removal and/or installation, When the technician commits, Then exactly one request is sent with the asset ETag and an idempotency key, the previewed note is the stored note, and the new record appears with the server's attribution and a new ETag.
- AC-C Given a stale ETag (412), Then nothing is written, the input is kept and "Reload latest" is offered; the retry after reload uses the new ETag and a new key. A double click sends one request. A lost response is retried with the same key and is recorded once.
- AC-D Given the server refuses (occupied slot, component already installed, removed installation gone), Then the reason is shown and nothing is recorded.
- AC-E Given an asset that is not assigned to the user, a custody-only asset, or a non-Technician role, Then the asset is shown read-only with a banner and no form; a forced write is refused by the server (403 or 404).
- AC-F Given a service tag or QR token that is outside the user's scope, Then the message says it is not available and never repeats the tag or token.
- AC-G Given sign-out or a different user signing in, Then every record, list and unsaved input is dropped.

### Verification status (honest)
| AC | Evidence | Unverified |
|---|---|---|
| AC-A | `AssetRepairViewModelTests` (demo adapter), `HttpAssetRepairApiTests` (every field mapped, contract-checked), `AssetRepairIntegrationTests` lookup by tag, list and QR (real composed API) | WPF rendering (`NATIVE_WINDOWS_UI_UNVERIFIED`); a Windows host |
| AC-B | `AssetComponentChangeTests`, `AssetNotesComposerTests`, adapter body/header tests; integration install, replace and removal-only with the previewed note equal to the stored note | server behaviour beyond the composed candidate; human review of the candidate |
| AC-C | demo-adapter tests (412, key reuse, in-flight guard); integration: 412 with nothing written, identical retry replays, lost-response retry records once | real network timing |
| AC-D | adapter error mapping for every documented code; integration `occupied_slot` | `component_already_installed` and `unique_conflict` are mapped and unit-tested but not provoked on the real API (the client only creates new components) |
| AC-E | view-model tests; integration: second technician (404), custody-only technician (read-only, 403), AssetAdmin and Supervisor (read-only, 403) | the exact role matrix in production |
| AC-F | view-model and integration tests (message does not contain the tag or token) | |
| AC-G | `Reset` tests (including a late answer after reset) | wiring of `IModuleReset` into sign-out is in the shell (lead) |

## Failure, concurrency, audit and privacy behavior
Server records the audit trail. No customer or employee personal data in fixtures; synthetic identifiers only. Error text is chosen from status and stable code and never contains tags, tokens, notes or serials; only the correlation id.

## Decisions and open questions for the backend owner
1. No ticket-to-asset link: ticket-based "repair work" is replaced by the scoped asset list. Ticket to asset navigation needs a contract field.
2. After a removal the API returns only installation ids; the removed part's category, serial and condition are readable later only through the note block the client writes. A `GET` for historical installations would remove that dependency.
3. Lists are cursor-ascending only (oldest first). Beyond 2000 rows the newest entries are not reachable; the client flags the cut but cannot page backwards.
4. `GET /assets` for a technician returns custody assets too (read-only here); there is no filter for "assigned to me".
5. Which verification items are mandatory is a business decision; the client keeps free rows.
6. Fate of the removed part (return to stock, defective bin) is outside the system.
