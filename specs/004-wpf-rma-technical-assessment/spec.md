# SPEC-004 — WPF external product RMA technical assessment

**Status:** Draft, implemented against the **published, unmerged** product-service contract (development candidate `383d2df`, draft PR 26; `docs/api/product-service.md`, pinned OpenAPI in `apps/desktop/Goldtech.Desktop.Core.Tests/Contract/`). The real HTTP adapter and the view models are built and tested against the composed candidate API (Linux, synthetic accounts). The contract still needs human security/schema review; no Windows runtime, UI automation or print-layout verification has been performed (`NATIVE_WINDOWS_UI_UNVERIFIED`). **Evidence classification:** published candidate contract + SPEC-000 FR-008/FR-009, ADR-0002/0003 and Stitch screen D-T4 (visual concept only).
**Owner:** TBD (assign a named human). Supersedes the earlier proposed port of issue #9.

## Context, problem and goals
Customer or retailer products (for example Logitech or LG) are serviced under RMA. Web owns intake, assignment and release/return; WPF owns the technical work: bench inspection, diagnostic and repair records, the technician's recommendation, completion of the technical assessment and printable technical service information.

## Non-goals and boundary conditions
- **Externally owned products are not internal assets** (ADR-0003): no ITAM tag, custody, or link into internal asset history from this workspace.
- No product intake, assignment, release or return (Web), no financial warranty settlement, no purchasing or supplier logistics, no physical-bin routing, no hardware-bench integration, no photos or attachments.
- No digital or cryptographic signing: signatures and approvals are on paper outside the app; printed output has blank signature fields and no forged approval.
- No AI in this spec (SPEC-005); the contract defines no accept target for an RMA narrative. Hiding a control is not authorization; the API decides.
- The WPF port exposes only list, get, history, report, start, save and complete. A boundary test (reflection) keeps it that way.

## Actors and resource-scope permissions (as published)
The **assigned Technician** sees only cases assigned to them (other cases answer 404), starts the assessment, saves it and completes it. ServiceStaff registers intake and releases; a Supervisor assigns. Other roles can read cases but receive 403 (`assigned_technician_required`) on technical writes; the WPF view then turns read-only. The server is the only policy authority.

## Requirements
- FR-001 List the cases the server shows the signed-in user (bounded paging, oldest number first) and filter them by RMA reference, product serial or model. The API has no search route; the filter works on the loaded cases and says so.
- FR-002 Show intake and ownership read-only: customer reference, model, serial, customer-reported issue, condition at intake, received date. Mark it clearly as a customer product.
- FR-003 Start the assessment of an assigned case (`Assigned` to `Assessing`).
- FR-004 Record bench findings as technician-entered rows (area, observation, result) plus a diagnosis, stored as plain readable text in the server `findings` field (see "Text format").
- FR-005 Record repair and diagnostic actions as append-only lines in the server `evidence` field; saved lines are read-only, new lines are appended, and the server event carries actor and time (no client timestamps). Parts used and minutes spent exist only inside the line text.
- FR-006 Record a **recommended technical disposition** (recommendation label plus notes, 200 characters in total) in the server `disposition` field. It is a recommendation; approval and release are outside WPF.
- FR-007 Save writes findings, disposition and evidence together (the server requires all three nonblank; every save is an immutable event revision). Completion requires the saved record; completed (`Assessed`) and `Released` cases are read-only.
- FR-008 Show the server event history (intake, assign, start, each saved revision, complete, release).
- FR-009 Print a technical service report built from the server `/report` data: draft watermark while `isDraft`, **blank** paper signature and approval fields, no digital signature, no AI text (SPEC-000 FR-009).
- FR-010 Same safety behavior as SPEC-002: quoted version as If-Match, one Idempotency-Key per logical submission (reused only for an identical retry), duplicate-submit guard, error mapping from stable codes, latest-wins loading, retained input, sign-out reset.

## Business rules and state transitions
Server lifecycle: `Received` -> `Assigned` -> `Assessing` -> `Assessed` -> `Released` (assign, start, complete and release are separate permissions; release is final in this slice). Only `Assessing` is editable in WPF; `Assigned` offers "Start assessment"; the other states are read-only with an explanation. A stage this client does not know is shown as unknown and read-only. Bounds: findings and evidence 10000 characters, disposition 200, none blank.

## Text format (presentation of three free-text fields)
The server stores plain text; WPF keeps the structured editing of the approved design by writing a documented, deterministic format (`AssessmentTextCodec`): `BENCH FINDINGS` rows `N. [PASS|FAIL|NOT TESTED] area | observation`, a `DIAGNOSIS` block indented by two spaces, a disposition of `<label>[ - notes]`, and `REPAIR AND DIAGNOSTIC ACTIONS` numbered lines. A text is shown as structured **only if re-encoding it reproduces it exactly**; anything else (for example text written in Web) is shown raw, saved as typed, and never rewritten, reordered or dropped. The disposition vocabulary (repair, swap, no trouble found, out of warranty as technical observation, further evaluation) is a design assumption plus the backend example wording, to be confirmed with the business.

## Acceptance criteria (Given / When / Then)
- AC-A Given a case, When opened, Then intake data is read-only, labelled as a customer product, and no asset or release controls exist.
- AC-B Given an assessment in progress, When the technician saves, Then the server records a revision with attribution; a stale version (412) keeps the input and offers "Reload latest".
- AC-C Given an assessed or released case, Then every field is read-only; completion before a saved assessment is refused by the server (409 `assessment_required`) and the view model does not offer it.
- AC-D Given the print action, Then the report comes from the server, has blank signature fields, and carries the draft watermark while the server says `isDraft`.
- AC-E Given any attempt to assign, release or return the product, Then no such control or port operation exists in WPF (a raw release attempt by the technician returns 403).
- AC-F Given a 403, Then the workspace is read-only; given a 404 the case is reported as not assigned to the user.

## Failure, concurrency, audit and privacy behavior
Server audit and immutable events. Customer and retailer data are personal/commercial data: synthetic values only in fixtures, no record content in logs or error text (messages come from stable error codes). An unreadable history or report shows an explicit message and never blocks editing; a failing real adapter never falls back to demo data.

## Implementation status (client side)
| Item | State |
|---|---|
| FR-001..FR-003 list, filter, read-only intake, start | Done; real adapter + view models verified against the composed candidate (Linux) |
| FR-004..FR-007 findings/diagnosis, repair actions, disposition, save, complete | Done; codec has round-trip, hostile-input and fuzz tests; server accepted the codec output in the integration run |
| FR-008 history | Done (read-only, bounded paging) |
| FR-009 printable report from `/report` | Pure builder tested; FlowDocument preview and print command built but **not verified on Windows** |
| FR-010 safety behavior | Done (mock and integration tests) |
| Layout at the 1000 px minimum window width | Reworked (scrolling page, star columns with minimum widths, single detail column); **not verified on a Windows display** |
| Contract acceptance, Windows UI and print review, CI | Open |

## Unanswered questions / explicit assumptions
1. The disposition vocabulary and the structured-row format are client conventions inside free-text fields; Web and the AI seam read them as text. Should the backend publish a structured assessment (or a vocabulary)?
2. Because the server requires findings, disposition and evidence on every save, a partial draft cannot be saved; the UI asks for all three. Is that intended?
3. Technician and actor names are not available (ids only); the report and history show short ids.
4. Photos/attachments remain out of scope (need a safe-attachment API and a privacy decision).
5. The draft-origin and AI narrative reader for `product_service_case` has no accept target yet (see contract mapping).
