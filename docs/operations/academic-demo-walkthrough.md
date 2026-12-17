# Goldtech Academic Staging Demonstration Walkthrough

> **Environment Designation:** Academic Staging Demonstration for **Goldtech International Distributors, Inc.** (IT110 System Integration and Architecture).
> - **Web Service Portal (Academic Staging):** `https://goldtech-service-portal.onrender.com`
> - **Public Showcase & Downloads:** `https://goldtech-service-portal-landing.netlify.app`
> - **AI Assistance Status:** Disabled (`Ai__Enabled=false`); all demonstrations run on the verified manual practical workflow.
> - **Scope Notice:** This walkthrough demonstrates an academic staging system with fictional synthetic records (`@goldtech.example`). It does not represent official Goldtech production acceptance, company endorsement, or external sign-off. Paper signatures, purchase authorization, and external vendor approvals intentionally remain outside the software.

## Prerequisites

- **Web Portal:** Modern desktop/mobile browser pointed at `https://goldtech-service-portal.onrender.com`.
- **Technician Desktop Workbench (WPF):** Versioned Windows x64 portable ZIP (unsigned academic build) configured for `https://goldtech-service-portal.onrender.com`.
- **Field Mobile App (Flutter):** Versioned Android arm64 APK (truthfully labeled `test-signed` evaluation build) configured for `https://goldtech-service-portal.onrender.com`.
- **Accounts:** Synthetic role accounts provisioned in the staging database (Requester, Technician, AssetAdmin, ServiceStaff, Supervisor, AccountAdmin) — never enter real employee credentials or company records.

---

## 1. Employee Self-Service Support Request (Web)

1. Sign in as a **Requester** on the Web portal (`HttpOnly` session cookie + CSRF token).
2. Submit a new IT support request describing a workstation hardware or network issue.
3. Open the created ticket detail page and confirm:
   - Status is `Open` with source attribution `Web`.
   - Requester can track status and timeline events without seeing internal technician-only AI/draft provenance (`F-30`).

## 2. Traditional Assisted Intake & Duplicate Protection (Web)

1. Sign in as a **Technician** or **Supervisor** and open **Manual Intake**.
2. Record an assisted request received via **Walk-in**, **Phone**, **VoIP**, or **Viber** on behalf of an employee.
3. Rapidly double-click Submit (or press Enter twice) to demonstrate synchronous client submission locking and stable idempotency-key reuse (`F-28`): only **one** ticket is created in PostgreSQL.

## 3. Technician Queue, Verified Diagnosis & Repair (WPF vs. Web Ownership)

1. Open the **WPF Desktop Workbench** and sign in as an assigned **Technician**.
2. Load the live work queue, claim the ticket, add a dated work log, and record a structured **Verified Diagnosis** (cause category, outcome, and technical evidence).
3. Resolve the ticket from WPF once the current work cycle has a verified resolution-eligible diagnosis.
4. Open the same ticket in the **Web Portal** to confirm platform ownership (`ADR-0002`, `F-29`): the Web technical panel displays full technical history, work logs, and diagnosis in **read-only** mode with guidance directing technical execution to WPF.

## 4. Internal Equipment Registration & Optical QR Field Inspection (Web + Flutter)

1. Sign in to the **Web Portal** as **AssetAdmin** and register a **Goldtech-owned internal asset** (separate from customer RMA products), assign custody/technician, and open its printable QR service tag label (`GT-xxxx`).
2. Open **Goldtech Field (Android)** as the **assigned Technician** and scan the printed QR tag:
   - Confirm single-operation scanner lock prevents duplicate lookups during repeated camera frames (`F-25`).
   - Confirm `"Record On-site Check"` is enabled only for the assigned Technician (and hidden/denied for Supervisors or unassigned Technicians, `F-24`).
3. Submit an explicit observed condition and inspection note; refresh the asset record in Web to confirm immediate cloud persistence.

## 5. Component Lifecycle & Reinstallation History (Web + WPF)

1. In the **WPF Asset Maintenance** view, install or replace a tracked component (e.g., SSD or RAM module) on an internal asset.
2. Demonstrate reinstalling a previously removed component using its existing `InstalledComponentId` (`F-30`) rather than fabricating a duplicate component record.
3. Verify the append-only `ComponentChanges` and `AssetHistory` timeline in both WPF and Web.

## 6. Customer Product RMA Intake, Assessment & Supervisor Handover (Web + WPF)

1. In the **Web Portal**, log an incoming **Customer/Retailer Product Service / RMA** case (distinct from Goldtech internal assets).
2. In **WPF**, open the RMA case as the assigned Technician, record initial assessment notes, and save the draft.
3. Demonstrate **Supervisor Handover (`F-14`)**: as a **Supervisor**, reassign the `Assessing` RMA case to a replacement Technician with a recorded reason.
4. Confirm in WPF that:
   - Historical assessment notes and original attribution are preserved verbatim.
   - `AssessmentReconfirmationRequired` blocks immediate completion until the replacement Technician explicitly reviews and reconfirms (even without changing text) via **Save Draft**, then completes evaluation.
5. Complete final return/release tracking in the **Web Portal**.

## 7. Printable Service Documentation (Web + WPF)

1. Open printable views for a **Support Ticket Summary**, **Customer RMA Service Report**, and **Asset QR Label**.
2. Trigger browser print preview and confirm layout renders cleanly under the strict same-origin Content-Security-Policy (`F-19`) with zero console CSP violations.
3. Note that physical sign-off lines remain paper-based outside the application by design.

## 8. Cross-Platform Data Consistency

1. Perform a status change or work log in WPF and an on-site inspection in Flutter.
2. Refresh the corresponding ticket, asset, and RMA detail pages in the Web Portal to confirm all three clients read and write through the single ASP.NET Core policy authority backed by PostgreSQL 18 (zero direct client DB access).

## 9. Role Authorization, Honest Analytics & Fail-Closed Session Safety

1. Open **Reports** as a **Requester**, **Technician**, and **Supervisor/AuditReviewer**:
   - Confirm a single `GET /api/v1/reports/operational-summary` request (`F-04`) returns role-scoped PostgreSQL aggregates.
   - Confirm restricted datasets display explicit scope labels (`Restricted`, `Personal`, `Assigned`, `Company-wide`) rather than misleading fake zeros (`F-23`).
2. Demonstrate **Fail-Closed Logout (`F-05`, `F-06`)**:
   - In Web, open two tabs, sign out from Tab 1, and confirm Tab 2 clears state and refuses silent session restoration; verify CSRF refresh recovery (`F-20`).
   - In Flutter, sign out (including offline behavior) and confirm local session storage and cached state are cleared immediately with truthful remote-revocation status.

## 10. Security, Reliability & Recovery Safeguards

Highlight the operational controls verified prior to academic staging release:
- **Zero-Trust Server Authority:** ASP.NET Core enforces resource-scoped RBAC, ETag optimistic concurrency, idempotency replay authorization (`F-37`), and NUL-byte input validation (`F-38`).
- **Two-Stage Populated Release Cutover (`F-01`):** `goldtech_runtime` stays `NOLOGIN` during migration and candidate bootstrap (`200 {"status":"maintenance_bootstrap"}`), preventing previous images from writing to a migrated database.
- **Encrypted Backup & Forward Recovery (`F-07`, `F-12`):** Pre-migration `pg_dump` + roles backups are GPG-encrypted with separated `0600` recovery keys and verified via isolated PostgreSQL 18 restore; post-cutover recovery uses unique forward-compatible recovery attempts without destructive down-migrations.
- **Least-Privilege Runtime & Bounded Retention (`F-11`, `F-17`, `F-33`):** `goldtech_runtime` is verified against the full 22-table privilege matrix (`NOINHERIT`, append-only audit tables, read-only migration history, protective PostgreSQL triggers for `AccountAdmin` membership and protected accounts), while expired `Sessions` and `Commands` are cleaned in bounded batches paused during maintenance barriers.

## 11. Account Administration, Activation & Assisted Recovery (`v1.3.0-staging`)

1. **Protected Account Administration (Web Only):** Sign in to the Web Service Portal as an authorized synthetic `AccountAdmin` (non-technical accounts and ordinary `Technician`/`Requester` accounts receive `403` on `/api/v1/accounts`).
2. **Employee Onboarding & One-Time Activation:** Provision a fictional employee account (`PendingActivation=true`), issue a single-use activation code (hash-only storage, never exposed in URLs or logs), and activate the account on the canonical Web `/activate` page so the employee chooses their own password.
3. **Self-Service Password Change & Session Revocation:** Sign in as the employee, change the password via **Account Security**, and confirm all existing Web, Windows, and Android sessions are invalidated immediately.
4. **Administrator-Assisted Password Recovery:** Follow the external identity verification procedure (`docs/operations/account-recovery-runbook.md`), confirm recent administrator reauthentication, issue a short-lived one-time reset code, redeem it once on `/reset-password`, and confirm replay attempts fail safely without account enumeration.
5. **Employee Offboarding & Protected Safeguards:** Inspect outstanding ticket/asset/RMA responsibility counts before disabling a temporary or departing synthetic account; confirm active sessions are revoked immediately while historical work attribution remains intact and protected `AccountAdmin` privileges cannot be granted or modified through ordinary HTTP endpoints.
