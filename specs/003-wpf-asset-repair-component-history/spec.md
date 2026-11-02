# SPEC-003 — WPF internal asset repair and component history

**Status:** Draft. Application layer + demo fixtures; HTTP adapter blocked on issue #8 (no asset/repair routes in `docs/api/openapi-v1.json`). **Evidence classification:** proposed design from SPEC-000 FR-003/FR-006, ADR-0002/0003, `docs/api/api-contract.md` (proposed) and Stitch screen D-T5.
**Owner:** TBD (assign a named human). Depends on backend contracts that **do not exist** in `docs/api/openapi-v1.json` @ `50c4a29`.

## Context, problem and goals
When a ticket needs hardware work on a Goldtech-owned computer, the technician must record which component was removed and which was installed, with the machine's component and maintenance history visible. WPF owns the technical record; Web owns asset registration and service tags (ADR-0002).
Goals: look up the internal asset linked to the work, show its history read-only, and record component removal/installation/replacement through the backend as one auditable operation.

## Non-goals and boundary conditions
- No asset registration, service-tag issuance or custody transfer (Web, IT-restricted). No purchasing, supplier logistics, inventory or ERP synchronisation.
- **Internal assets are not customer products** (ADR-0003): repairs link to an `InternalAsset` by explicit type and key; external product work is SPEC-004.
- No cryptographic ledger, Autopilot/Intune/TPM attestation, hardware telemetry, bench-sensor integration or physical-bin routing (all shown in D-T5 but unspecified; see design note).
- No digital signatures; paper approvals stay outside the app. No AI in this spec (SPEC-005).
- Hiding a control is not authorization; the API decides.

## Actors and resource-scope permissions
Assigned Technician (writes). Supervisor (read, as the API allows). Others per API. Exact roles for repair records are **unconfirmed**.

## Requirements
- FR-001 From a ticket or repair context, look up the linked internal asset (read-only): service tag, description/specifications, authorized assigned user and location.
- FR-002 Show component history, maintenance history and related repair records for that asset (read-only, server-provided, attributed).
- FR-003 Start or open a repair record linked to the ticket and the internal asset (type and keys explicit; never a customer product).
- FR-004 Record one component change: removed part (category, identifier/serial, condition or reason), installed part (category, identifier/serial), slot/location, notes.
- FR-005 Removal and installation are submitted as one command so history is never half-written; the server validates uniqueness, ownership and state.
- FR-006 Post-installation verification items are entered by the technician as facts (result plus free-text evidence). They are never auto-ticked or inferred.
- FR-007 History is append-only; each entry shows server-set actor and time.
- FR-008 Same safety behavior as SPEC-002: ETag/`If-Match`, `Idempotency-Key`, duplicate-submit guard, 401/403/404/409/412 handling, unsaved input retained, cancellable loads.
- FR-009 Printable technical service information with blank paper signature fields (later work package; SPEC-000 FR-009).
- FR-010 Serial entry works with a keyboard-wedge barcode scanner (a focused text field); no camera scanning in WPF.

## Business rules and state transitions
Part-uniqueness (a part cannot be installed in two places), asset ownership checks and repair state transitions are server-defined. The client may show non-authoritative hints (for example a category mismatch warning) but never blocks or approves on its own.

## Acceptance criteria (Given / When / Then)
- AC-A Given a ticket linked to an internal asset, When the workspace opens, Then asset identity and histories are shown read-only.
- AC-B Given valid removed and installed parts, When the technician commits, Then exactly one request is sent and the new history entry appears with the server's attribution.
- AC-C Given a stale version (412), Then input is kept and a reload is offered; a duplicate submit sends one request.
- AC-D Given the server rejects a part (already installed elsewhere), Then the reason is shown and nothing is recorded.
- AC-E Given a customer product identifier, Then it cannot be selected as the asset (separate type).
- AC-F Given a 403, Then the form is read-only.

### Verification status (honest)
All evidence below is **mock**: view-model tests against `DemoAssetRepairApi`, which implements the PROPOSED (issue #8) contract with synthetic data. None of it is backend, contract or Windows evidence.

| AC | Mock-tested (Core.Tests `Assets*.cs`) | Unverified |
|---|---|---|
| AC-A | identity, installed components, component/maintenance/repair histories shown; lookup is read-only | real API shape; WPF rendering (`NATIVE_WINDOWS_UI_UNVERIFIED`) |
| AC-B | one request per commit; new entry carries server actor/time and repair id | server atomicity and audit |
| AC-C | 412 keeps input, reload offered, retry uses a new key; double-click sends one request; network retry reuses the key | real ETag/Idempotency-Key semantics |
| AC-D | "already installed elsewhere" reason shown, history and components unchanged | real rejection codes (proposed: `part_already_installed`, `removed_part_not_installed`) |
| AC-E | `InternalAssetKey` is the only asset key in the port and records; demo server rejects a customer product identifier (`not_internal_asset`) | server-side type separation |
| AC-F | 403 makes the form (and the open action) read-only, input kept | real role rules for repair records (open question 5) |

Also mock-tested: latest-wins asset loads and post-write refresh, cancellable load, verification entries start "NotRecorded" and only complete technician-entered facts are sent, category-mismatch hint never blocks. FR-009 (printable sheet) is not built.

## Failure, concurrency, audit and privacy behavior
Server records the audit trail. No customer or employee personal data in fixtures; synthetic identifiers only. Logs and error text never include record content, only correlation ids.

## Unanswered questions / explicit assumptions
1. Data model and endpoints for asset read, repair, component change and history (proposed: `POST /api/v1/repairs/{id}/component-changes`); none published.
2. Source of the replacement-part list (free entry vs an inventory list) and whether stock reservation exists.
3. Which verification checklist items are mandatory (business decision).
4. Fate of the removed part (defective bin, return to stock) in or out of the system.
5. Roles that may write repair records. Contract request: see the linked issue.
