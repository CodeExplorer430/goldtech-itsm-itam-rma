# WPF module ↔ frozen backend contract mapping

Module decisions were made against development candidate `383d2df` (draft PR #26, handoff in issue #5). The pinned copy is now
`docs/api/openapi-v1.json` as of `b439281` (adds the AI capabilities route and consent field, SPEC-006, and the optional `provenance.editPolicy`):
`Goldtech.Desktop.Core.Tests/Contract/openapi-b439281.json` (sha256 in `ContractSnapshot`). **Unmerged and unapproved:** PR #1 and the
asset, product-service and AI PRs still need human security/schema review. Codex: "Do not derive business policies from mock UI
types". This document records, per UI feature, what the project documents require, which backend field carries it, and the decision.

Rule applied (user decision 2026-11-05): build a feature **if the project documents require it**, using only fields the contract
publishes; otherwise drop it and say so. Never invent a server field, never persist outside the API, never show a local-only
value as saved.

## Project requirements that apply
- FR-008 and `docs/architecture/platform-ownership.md`: WPF **writes** RMA technical findings/disposition and repair component history; Web owns RMA intake/release and asset administration; Flutter owns field scan/inspection.
- AC-03 (WPF component replacement keeps prior/current component history), AC-04 (Web intake → WPF assessment → Web release; customer product separate from owned asset; disposition audited).
- ADR-0003 (internal assets and customer products are different things), ADR-0004 and `docs/ai/ai-documentation-assistant.md` (human-reviewed drafting only, originals retained).
- AGENTS.md: paper signatures, purchase authorization and external approvals stay outside the app; no inventory stock, purchasing or bulk import.

## Assets (SPEC-003)
| Feature (mock UI) | Document basis | Contract field | Decision |
|---|---|---|---|
| Look up asset by service tag | AC-02/03 | `GET /assets` (scoped, UUID cursor) → match `serviceTag`; `GET /assets/qr/{token}` | Build. Bounded paging, client-side tag match; a 64-hex input is treated as a QR token. No invented search route |
| Ticket-based "repair work" list | none (SPEC-003 AC-A is the client's own text) | none (no ticket↔asset link) | Replace with "My assigned assets" (`GET /assets`, technician sees assigned assets). Ticket→asset navigation is a documented gap to raise with Codex |
| Asset identity, specs, condition, location, custodian | registry contract | `AssetView` | Build, read-only |
| Installed components | AC-03 | `GET /assets/{id}/components` (`installationId`, `componentId`, `category`, `serialNumber`, `slot`) | Build, read-only; installation id kept for removal |
| Component history | AC-03 | `GET /assets/{id}/component-changes` (numeric cursor) | Build |
| Asset history, inspections | registry/technical | `/history`, `/inspections` | Build read-only (inspection **writing** is Flutter-owned) |
| "Repair record" opened per ticket | none | none | Drop. The unit of work is the asset's component-change session keyed by asset id and its ETag |
| Component change (remove + install atomically) | AC-03 | `POST /assets/{id}/component-changes {removedInstallationId?, newComponent?{category,serialNumber?}, slot?, notes}` with `If-Match` = asset ETag and `Idempotency-Key` | Build. Removal by installation id; stock components (`installedComponentId`) are not offered (no inventory) |
| Removed-part condition, verification checks | none (Stitch D-T5 design only) | none (only `notes`, 1..2000) | Keep as a labelled block **inside `notes`**, shown to the user in a preview before commit. Immutable server record, human-readable by Web/Flutter. Not a separate field |
| 403 `technician_required`, 404 for other technicians | technician-assignment rule | problem codes | Read-only banner; no write controls |
| 409 `occupied_slot`/`component_already_installed`/`unique_conflict`, 412, 428 | technical contract | problem codes | Explicit messages; 412 → reload latest and keep the user's input |

## RMA technical assessment (SPEC-004)
| Feature | Document basis | Contract field | Decision |
|---|---|---|---|
| Find a case by reference or serial | AC-04 | `GET /product-service-cases` (`after`/`limit`, oldest first); no search route | Build as bounded paged list with client-side filter on `rma.reference`/`product.serialNumber` |
| Case, product, stage | AC-04 | `CaseDto`; status `Received`/`Assigned`/`Assessing`/`Assessed`/`Released` | Build. Five-state stage; only `Assessing` is editable; `Released` read-only. Technician cannot release or intake |
| Start assessment | AC-04 | `POST /{id}/start {}` | Build (new command; the mock had none) |
| Findings list (area / observation / result) | FR-008 (findings) | `findings` text (≤10000) | Keep, serialized by a documented codec into the `findings` text as plain readable lines; tolerant parser; unknown text is shown raw |
| Diagnosis | FR-008 | no field | Fold into the same findings text as a labelled section (no separate persistence) |
| Disposition recommendation | FR-008, AC-04 | `disposition` text (≤200) | Keep as a labelled short recommendation (enum label + notes within 200 chars); it stays a recommendation, never a decision |
| Repair/diagnostic actions (append-only) | none requires a log; Stitch D-T4 | `evidence` text (≤10000); each `/assessment` save is an immutable event revision | Keep as an append-only section of `evidence`; earlier lines are read-only in the UI; server history retains each revision |
| Minutes spent, parts used | none | none | Text inside the repair-action line only if entered; no numeric field |
| Package contents | none (Web intake) | none | Drop |
| Service history | AC-04 | `GET /{id}/history` | Build read-only |
| Printable report | printable records | `GET /{id}/report` (`physicalSignature`/`approvalSignature` blank) | Build from the server report; blank paper-signature fields; never a digital signature |
| Complete evaluation | AC-04 | `POST /{id}/complete {}` (requires saved assessment) | Build; frozen afterwards |
| Release / intake / return / approval | Web-owned | ServiceStaff routes | Not in WPF (boundary test) |
| RMA narrative drafting | docs/ai | `POST /ai/document-drafts` `recordKind=product_service_case` | Out of scope: the contract defines no accept target for the narrative. Question for Codex |

## AI documentation editor (SPEC-005)
| Feature | Document basis | Contract field | Decision |
|---|---|---|---|
| Say where the text goes, and ask before it leaves | SPEC-005 FR-014..016 | `GET /ai/capabilities`; `externalProcessingConsent` on the draft request | Build. Anything but a clear local answer is treated as external; the consent box starts unticked and covers one request |
| Request a work-log wording suggestion | docs/ai | `POST /ai/document-drafts {task: "refine_worklog", recordId: ticketId, sourceVersion: ticket.version, sourceText, language}` | Build. Assigned technician only; stale version → 412 |
| Result | docs/ai | `{status: suggested|needs_clarification, suggestion, warnings, requiresUserReview, sourceText, sourceVersion}` | Build; warnings (`fidelity_review_required`, `remove_sensitive_input`, `instruction_like_source`) shown as text |
| Accept | ADR-0004 | `POST /tickets/{id}/worklogs {text, draftOrigin: {sourceText, reviewAccepted}}` with `If-Match` and `Idempotency-Key` | Build. `sourceText` is the server-echoed original; `reviewAccepted` only when the technician ticked the facts-confirmed box. Omitted for manual saves |
| Failure | docs/ai | 400/403/404/412/413/428/429/502/503/504 | Manual editor stays; error text never contains source or suggestion |
| Provenance listing | spec 007 | `GET /tickets/{id}/draft-origins` | Used by E2E verification only; no UI in this slice |
| Ticket-level `refine_ticket` | Web-owned | requester only | Not offered |

## Test strategy implied
Every adapter has (a) stub-handler tests that run each captured request and canned response through `ContractSnapshot`, (b) real-API
integration tests (`Kind=Integration`, `tools/composed-backend.sh`; the model runtime is replaced by `tools/fake-ollama.py`, so AI success
paths are **not** model evidence). Demo adapters stay for `--demo` only and are never a fallback.

## Implementation notes and open questions (2026-11-05, after the adapters were built)
Deviations from the table above, all conservative and visible in the UI:
- **Assets:** the component-change note also carries "Removed part" / "Installed part" lines (category, serial, slot) because a removal returns only installation ids and no route reads historical installations; the note is the only readable record. Lists page oldest-first and stop at 20 pages of 100 (the UI says when lists were cut). `GET /assets` has no "assigned to me" filter, so custody assets are listed read-only.
- **RMA:** the server requires findings, disposition and evidence to be nonblank on **every** assessment save, so one save writes all three and a first save needs at least one repair action; partial drafts cannot be saved. Disposition recommendation labels (including "Further evaluation recommended", the backend example's wording) fit in 200 characters with a 158-character notes limit. Text the codec does not recognise (for example written by Web) is shown raw and preserved. Only the case's assigned technician is offered Start/Save/Complete.
- **AI:** `sourceVersion` is the ticket version at request time; after any reload the host pushes the current version, so a request always carries the version current at that moment. A 412 never retries silently.

Questions for the backend owner (Codex):
1. The RMA assessment event `detail` is the serialized command with PascalCase names and the full findings/evidence text; its shape is not in the OpenAPI. Is that intended, and who may read history (the full text is copied on every revision)?
2. May partial assessment drafts be saved (all three fields are currently required)?
3. Web must not parse or restyle the client text formats (RMA findings/evidence/disposition sections, asset note blocks): please confirm.
4. Ticket-to-asset link and a "historical installation" read route are missing (SPEC-003 AC-A).
5. The accept target for RMA narrative drafting (`recordKind=product_service_case`) is undefined, so WPF does not offer it.
6. ETag descriptions in the OpenAPI still say "ticket" for asset and case routes; the backend request log records QR tokens in the URL path.
7. PR #6's "exactly 9 integration tests" expectation changes: `Kind=Integration` is now 48 tests (47 without the opt-in timeout test).
