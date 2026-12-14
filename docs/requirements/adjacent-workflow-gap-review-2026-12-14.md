# Adjacent Operational Workflow Gap Review (2026-12-14)

- **Scope:** Targeted read-only requirements and implementation gap review accompanying Issue `#163` (`specs/011-account-administration/spec.md`).
- **Baseline:** Protected `main` `1e0b15be778ed220c16ceca4fcc87bfeae96c485` (`v1.2.0-staging`).
- **Policy:** Identify concrete gaps without expanding into broad unapproved feature development.

## Summary Disposition Matrix

| # | Workflow Area | Required in Issue `#163`? | Disposition |
|---|---|---|---|
| 1 | Employee onboarding and offboarding | **Yes** | Implemented in Issue `#163` (`ACC-01`, `ACC-05`, `ACC-06`, `ACC-10`, `ACC-11`). |
| 2 | Intern access expiry | **Yes** | Implemented in Issue `#163` (`ACC-09`, fulfilling `WFA-03` / `ADR-0006`). |
| 3 | Management read-only reporting | **No** | Existing `Supervisor` + `GET /api/v1/reports/operational-summary` + printable/CSV export covers pilot reporting; speculative `ManagementViewer` role deferred unless non-IT direct login is explicitly requested. |
| 4 | Account and organizational metadata | **Yes (minimal)** | Implemented in Issue `#163` (`ACC-08`: `DisplayName`, `Department`, `SupportedOrganization`, `Site`, `AccessCategory`, `AccessExpiresAt`, plus `/auth/me` profile fields); no HRIS. |
| 5 | Asset custody recovery when employees leave | **Yes (narrow fix)** | Backend custody recovery (`userId: null`) already works; Issue `#163` adds offboarding counts visibility and permits `AssetAdmin` on `GET /api/v1/directory/requesters` for Web custody picker. |
| 6 | Work handover when technicians are disabled | **Yes (narrow fix)** | Backend ticket/RMA/asset handovers already work; Issue `#163` adds offboarding counts visibility, fixes `apps/web/src/routes/RmaPortal/RmaRelease.tsx` to expose `Assessing` handover + `reason`, and corrects doc `/reassign` -> `/assign` drift. |
| 7 | Support request attachments | **No** | Deferred — requires separate private object-storage, MIME/AV scan, and privacy specification. |
| 8 | Work assignment and status notifications | **No** | Deferred — external bots/messaging excluded by Constitution #9; manual refresh covers current pilot. |
| 9 | Preventive maintenance planning | **No** | Deferred — ad-hoc inspections + `WFA-04` routine tickets cover current pilot; scheduling belongs in a separate asset spec. |
| 10 | Software license inventory | **No** | Deferred — separate lightweight proposal authored in `docs/requirements/software-license-register-proposal.md`; not implemented until separately reviewed and approved. |

---

## Detailed Findings

### 1. Employee Onboarding and Offboarding
- **Existing implementation:** Operator CLI `--provision` (`src/Goldtech.Api/Program.cs`) creates accounts only; no HTTP lifecycle endpoints; `goldtech_runtime` lacked `INSERT` on `AspNetUsers` and `INSERT`/`DELETE` on `AspNetUserRoles`.
- **Existing approved requirement:** `SEC-01`, `SEC-02`, `ADR-0006` (amended 2026-12-14).
- **Operational gap:** No audited self-service password change, assisted recovery, disablement, reactivation, unlock, or ordinary role assignment without direct SQL.
- **Minimal solution:** `ACC-01`–`ACC-13` (`AccountAdmin` HTTP boundary with DB trigger protection, single-use activation/reset credentials, recent reauthentication, and target-attributed audit).
- **Security & privacy:** Mitigates privilege escalation via role allowlist, self-target denial, protected-account exclusion, DB trigger on `AccountAdmin`, and strict non-storage of secret credentials in `Commands`/logs.
- **Required for `#163`:** **Yes** (core scope).

### 2. Intern Access Expiry
- **Existing implementation:** `User` had `Enabled` only; no expiry column or request-time check.
- **Existing approved requirement:** `WFA-03`, `ADR-0006` (time-limited intern accounts).
- **Operational gap:** Time-limited intern access was unenforced if an admin forgot to manually disable the account.
- **Minimal solution:** Nullable `User.AccessExpiresAt` checked fail-closed via `TimeProvider` on auth, login, directory search, target validation, and credential redemption (`ACC-09`).
- **Security & privacy:** Fails closed even when Render Free idles; login preserves generic `401 Invalid credentials` (no expiry oracle).
- **Required for `#163`:** **Yes**.

### 3. Management Read-Only Reporting (`Supervisor` vs `ManagementViewer`)
- **Existing implementation:** `GET /api/v1/reports/operational-summary` gives `Supervisor` company-wide aggregates across Tickets, Assets, and RMA; `ExecutiveSummary.tsx` supports CSV export and printable paper-signature reports.
- **Existing approved requirement:** `platform-ownership.md`, `WFA-03` (`ADR-0006`: permissions, not job titles), Constitution #4.
- **Operational gap:** `Supervisor` is not read-only (it also allows assignment mutations and reading private ticket narratives). However, when IT management exports CSV/print briefings, no new role is needed.
- **Minimal solution:** Retain current role set; only add an aggregate-only `ManagementViewer` role in a future spec if non-IT management requires direct portal login without IT write authority or ticket-narrative read access.
- **Security & privacy:** Avoids speculative role sprawl and avoids granting `Supervisor` ticket-narrative visibility to non-IT executives.
- **Required for `#163`:** **No**.

### 4. Account and Organizational Metadata
- **Existing implementation:** `User` had only `Enabled` and `DisplayName`; `/api/v1/auth/me` returned only `{id, roles}`.
- **Existing approved requirement:** `SEC-04`, `data-handling.md` (data minimization), Constitution #9 (no HRIS).
- **Operational gap:** Admins lacked basic department/site/access-category context; clients could not display the signed-in user's own username or display name from `/auth/me`.
- **Minimal solution:** Bounded optional `Department`, `SupportedOrganization`, `Site`, `AccessCategory`, and `AccessExpiresAt` on `User` + additive profile fields in `/auth/me` (`ACC-08`).
- **Security & privacy:** Strict length and NUL validation; excludes payroll, gov IDs, and HR documents; organizational metadata never acts as a multi-tenant boundary.
- **Required for `#163`:** **Yes (minimal subset)**.

### 5. Asset Custody Recovery When Employees Leave
- **Existing implementation:** `POST /api/v1/assets/{id}/custody` (`AssetAdmin`) already supports `userId: null` (recover to stock) or transfer to an enabled user even when the prior custodian is disabled; `POST /api/v1/assets/{id}/technician-assignment` (`Supervisor`) already supports `technicianId: null` or reassignment. However, `GET /api/v1/directory/requesters` rejected `AssetAdmin` with `403`, forcing raw UUID entry in Web `AssetDetailSections.tsx`.
- **Existing approved requirement:** `SPEC-006` (`AR-03`), `ADR-0003`, Constitution #4 (physical handover stays offline).
- **Operational gap:** Offboarding admins could not see whether a departing user held custody/assigned assets, and `AssetAdmin` could not pick a replacement custodian by name in Web.
- **Minimal solution:** Surface `custodyAssets` and `assignedAssets` counts in `/api/v1/accounts/{id}/responsibilities` and allow `AssetAdmin` on `GET /api/v1/directory/requesters` (`ACC-10`). Never auto-clear custody on disablement.
- **Security & privacy:** Preserves `AR-03` (`AssetAdmin` = custody, `Supervisor` = technician); `/directory/requesters` exposes only minimized enabled `{id, username, displayName}`.
- **Required for `#163`:** **Yes (narrow discovery + directory lookup fix)**.

### 6. Work Handover When Technicians Are Disabled
- **Existing implementation:** Backend `POST /api/v1/tickets/{id}/assign` (`Open`/`Assigned`/`InProgress`), `POST /api/v1/product-service-cases/{id}/assign` (`Received`/`Assigned`/`Assessing` with `AssessmentReconfirmationRequired`), and `POST /api/v1/assets/{id}/technician-assignment` all work. However, Web `RmaRelease.tsx:258-259` hid the handover UI for `Assessing` cases and omitted `reason`; docs cited `/reassign` instead of `/assign`.
- **Existing approved requirement:** `WFA-08`, `F-14`, `SPEC-006`.
- **Operational gap:** Supervisors could not execute RMA `Assessing` handover from Web, and offboarding gave no count of active tickets/RMA cases held by a disabled technician.
- **Minimal solution:** Expose `Assessing` handover + optional `reason` in `RmaRelease.tsx`, surface active ticket/RMA counts in `/api/v1/accounts/{id}/responsibilities`, and fix `/reassign` -> `/assign` doc references.
- **Security & privacy:** Preserves explicit `Supervisor` write authority, `If-Match`/`Idempotency-Key`, diagnosis reset, and `AssessmentReconfirmationRequired`.
- **Required for `#163`:** **Yes (narrow counts + Web bug/doc fix)**.

### 7. Support Request Attachments
- **Existing implementation:** None (`Program.cs` caps request bodies at 1 MiB).
- **Existing approved requirement:** Security guardrails only (`SEC-04`, `threat-model.md`); no functional spec.
- **Operational gap:** No screenshot/document attachment upload.
- **Minimal solution:** Defer to dedicated attachment spec (private object storage, magic-byte validation, AV scan, resource-scoped downloads).
- **Security & privacy:** High risk (malware, polyglots, IDOR, accidental PII in screenshots, AI egress risk).
- **Required for `#163`:** **No**.

### 8. Work Assignment and Status Notifications
- **Existing implementation:** Manual refresh and low-frequency dashboard polling only.
- **Existing approved requirement:** Constitution #9 explicitly excludes automated messaging/Viber/telephony bots.
- **Operational gap:** No proactive assignment or resolution alerts.
- **Minimal solution:** Defer; future optional in-app feed derived from existing events without external messaging dependencies.
- **Security & privacy:** External channels risk PII/narrative egress and credential management overhead.
- **Required for `#163`:** **No**.

### 9. Preventive Maintenance Planning
- **Existing implementation:** Ad-hoc field inspections (`AssetInspections`) and routine service tickets (`WFA-04` `CauseStatus = NotApplicable`).
- **Existing approved requirement:** Operational context mention only (`SRS`); no scheduling spec.
- **Operational gap:** No recurring maintenance interval or due-date schedule per internal asset.
- **Minimal solution:** Defer to a future asset spec (`MaintenanceIntervalDays` / `NextMaintenanceDueAt`).
- **Security & privacy:** Low PII risk; must preserve `SPEC-007` inspection non-overwrite boundary.
- **Required for `#163`:** **No**.

### 10. Software License Inventory
- **Existing implementation:** None (`InternalAsset` tracks hardware only).
- **Existing approved requirement:** None; `AGENTS.md` and `data-handling.md` prohibit vendor licenses/keys in repo/staging.
- **Operational gap:** Business Unit Head manages software licensing outside the app, risking informal notes or key leakage if pasted into hardware specs.
- **Minimal solution:** Separate lightweight register proposal (`docs/requirements/software-license-register-proposal.md`) strictly excluding plaintext activation keys and procurement.
- **Security & privacy:** High secret-leakage risk if activation keys or third-party vendor credentials were ever stored.
- **Required for `#163`:** **No** (proposal only; awaits separate scope approval).
