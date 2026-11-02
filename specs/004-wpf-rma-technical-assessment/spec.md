# SPEC-004 — WPF external product RMA technical assessment

**Status:** Draft. Application layer + demo fixtures implemented against a PROPOSED port (issue #9); HTTP adapter blocked on issue #9 (no RMA paths in the published OpenAPI). Real mode reports the module Unavailable; synthetic content only with `--demo`. No backend, Windows runtime or print-layout verification yet. **Evidence classification:** proposed design from SPEC-000 FR-008/FR-009, ADR-0002/0003, `docs/api/api-contract.md` (proposed) and Stitch screen D-T4.
**Owner:** TBD (assign a named human). Depends on RMA/product-service-case contracts that **do not exist** in `docs/api/openapi-v1.json` @ `50c4a29`.

## Context, problem and goals
Customer or retailer products (for example Logitech or LG) are serviced under RMA. Web owns intake and return/release; WPF owns the technical work: inspection, diagnostic and repair records, technician recommendations, technical disposition and printable technical service information.

## Non-goals and boundary conditions
- **Externally owned products are not internal assets** (ADR-0003): no ITAM tag, no custody, no link into internal asset history from this workspace.
- No product intake, no return/release or dispatch (Web), no financial warranty settlement, no purchasing or supplier logistics, no physical-bin routing, no hardware-bench integration.
- No digital or cryptographic signing: signatures and approvals are on paper outside the app; printed output has blank signature fields and no forged approval.
- No AI in this spec (SPEC-005). Hiding a control is not authorization; the API decides.

## Actors and resource-scope permissions
Assigned/permitted Technician (writes assessment). Web RMA custodian approves disposition and releases (outside WPF). Exact roles are **unconfirmed**.

## Requirements
- FR-001 Look up an RMA/service case by reference or product serial (read-only registration data from the API).
- FR-002 Show intake and ownership information read-only: customer/retailer reference, product model and serial, customer-reported defect, package contents, intake date. Mark it clearly as a customer product.
- FR-003 Record bench inspection findings as technician-entered items (area, observation, result) and measured values typed by the technician.
- FR-004 Record diagnostic and repair actions performed (what was done, parts used, time spent) as append-only entries with server attribution.
- FR-005 Record a **recommended technical disposition** chosen from the server's vocabulary, plus notes. It is a recommendation; approval and release are outside WPF.
- FR-006 Save a draft and complete the technical evaluation as separate server-validated steps; completed evaluations are read-only.
- FR-007 Show technical status history for the case.
- FR-008 Print a technical service report with blank signature/approval fields and a draft watermark until final (SPEC-000 FR-009).
- FR-009 Same safety behavior as SPEC-002 (ETag, idempotency, duplicate guard, error mapping, cancellation, retained input).

## Business rules and state transitions
RMA lifecycle is distinct from the ticket lifecycle and is server-defined (not yet specified). The disposition vocabulary shown in the design (repair, swap, no-trouble-found, out-of-warranty) is a **design assumption** and must be confirmed with the business and the API.

## Acceptance criteria (Given / When / Then)
- AC-A Given an RMA case, When opened, Then intake data is read-only and labelled as a customer product with no internal asset controls.
- AC-B Given findings and a recommended disposition, When the technician saves, Then the server records them with attribution; a stale version (412) keeps input and offers reload.
- AC-C Given a completed evaluation, Then fields are read-only.
- AC-D Given the print action, Then the report has blank signature fields and a draft watermark if not final.
- AC-E Given any attempt to release or return the product, Then no such control exists in WPF.
- AC-F Given a 403, Then the workspace is read-only.

## Failure, concurrency, audit and privacy behavior
Server audit. Customer and retailer data are personal/commercial data: synthetic values only in fixtures, no content in logs or error text, safe attachment handling is required before any photo support.

## Implementation status (client side)
| Item | State |
|---|---|
| FR-001 lookup by reference/serial (read-only) | Done in view model + demo fixtures |
| FR-002 intake read-only, labelled customer product | Done; separate `Goldtech.Desktop.Core.Rma` types, no asset fields |
| FR-003 findings (area, observation, result), measurements typed | Done; result vocabulary is a design assumption |
| FR-004 repair actions append-only, server attribution | Done (demo attribution only) |
| FR-005 disposition recommendation from vocabulary + notes | Done; vocabulary and 500-char limit are design assumptions |
| FR-006 save draft / complete as separate steps; completed read-only | Done |
| FR-007 technical status history | Done (read-only list) |
| FR-008 printable report, blank signatures, draft watermark | Pure builder done and unit-tested; FlowDocument preview + print command built but **not verified on Windows** |
| FR-009 ETag, idempotency, duplicate guard, 412/403/409 mapping, cancellation, retained input | Done against the demo port |
| HTTP adapter, real-backend tests | **Blocked on issue #9** |

## Unanswered questions / explicit assumptions
1. RMA endpoints, lifecycle and disposition vocabulary (proposed: `POST /api/v1/product-service-cases/{id}/assessment`).
2. Whether bench photos are in scope (needs a safe-attachment API and a privacy decision).
3. Which structured test items a product type requires; whether measurements are free text.
4. Maximum note length and whether labor time and parts used are recorded.
5. Who may complete an evaluation; relation to the web custodian's approval. Contract request: see the linked issue.
