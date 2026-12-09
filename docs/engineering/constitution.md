# Engineering constitution — Goldtech IT 110

**Status:** Team baseline; proposed system behavior and deployment require client validation. **Beneficiary:** Goldtech International Distributors, Inc. only. No group-wide ownership claim.

## Invariants

1. Single API-first modular monolith; one PostgreSQL source of truth; clients never access DB directly.
2. Web = administrative intake/management (IT controls asset numbers); WPF = technician service work; Android = QR field work. Shared readonly lookups do not transfer ownership.
3. **InternalAsset ≠ CustomerProduct.** Do not conflate company asset custody with external product service/RMA intake.
4. Physical signatures, purchase/management approvals, inventory handover and paper authorization remain external; the system prints records and may reference approvals, never forges or replaces them.
5. Server owns authentication/authorization, state transitions, audit, validation, transactions, concurrency and report source data.
6. Mandatory AI = self-hosted, reviewable assistance (hosted synthetic-only inference is permitted for the academic pilot only under ADR-0008, never for real company records or production) refining ticket/work-log/report narratives. Original text preserved; no silent writes, invented diagnostics, auto-approval, remote control, or unsupervised tool calls. Model outage must not block core tasks.
7. Client-supplied historical records are evidence of *historical* practices, not confirmation of present availability, complete coverage, or approved requirements. No blanket claim of missing records.
8. Security/privacy by design: scoped RBAC and resource checks, minimal personal data, safe file attachments, redaction, HTTPS, logging controls, restore-tested backups.
9. No broad ERP/HRIS/accounting/POS, procurement, payment/settlement, MSP administration, NAS backup automation, remote infrastructure controls, biometric integration, or guaranteed Viber bot integration.
10. Real Windows build/UI verification for WPF. XP/7 may appear in inventory, but are not target desktop client platforms. Android client online-only first release. iOS optional, not committed.
11. Human-led SDD, evidence-based tests, no unverified success/approval claims. Keep architecture simple and minimize technical debt.

## Information sources and interpretation

- Historical client forms/inventories/archives and workflow image: **documented historical evidence** only.
- Student internship observation: **firsthand report**, not audited current operation.
- These specifications and ADRs: **proposed design**.
- A requirement becomes **verified client requirement** only on explicit current authorized confirmation.

## Definition of done for a feature

Spec accepted → contract/data policies reviewed → scoped implementation → security and edge-case tests → cross-platform integration test where relevant → evidence → docs update → CI checks → human review → no stray resources. Never fabricate evidence.
