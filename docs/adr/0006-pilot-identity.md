# ADR-0006 — Local academic pilot identity and session authority

**Date:** 2026-11-01 (amended 2026-12-11)
**Status:** User-approved development design; independent security review required before merge; not verified Goldtech policy.

## Context

No organization identity provider is configured. The user selected local pilot accounts rather than an unconfigured OIDC integration. Web and native clients require authenticated API access; PostgreSQL remains inaccessible to clients.

## Decision

Use ASP.NET Core Identity for password hashing, lockout and user management. Accounts and roles are provisioned by an operator; expose no public registration or role-management endpoint. Pilot roles are Requester, Technician and Supervisor. Apply record-scoped permissions on every API operation.

Use Secure/HttpOnly web cookies with CSRF validation and revocable opaque bearer sessions for native clients. Sessions expire after eight hours without sliding extension; expiry requires login again. Store native token secrets as hashes. Revoke on logout, account disablement and password/security-stamp changes; read current account/permission state server-side. Session creation/removal and corresponding login/logout security events commit together. Security history is append-only in application checks and PostgreSQL triggers. Login failures are generic and rate-limited; credentials and tokens must never enter application logs.

This is a first-party pilot session mechanism, not a public OAuth/OIDC authorization server. An eventual organization-provider migration needs a separate compatibility/security ADR and human review.

## Consequences

Every authenticated request depends on authoritative session/account validation, favoring immediate revocation over stateless scaling. Browser integration should use a same-origin HTTPS deployment and CSRF token retrieval. Native clients must store tokens in platform-protected storage and discard them on logout/expiry. No production identity, privacy retention or deployment acceptance is inferred.

## Practical workflow and module-role amendment — 2026-12-11

**Basis:** Owner-approved practical workflow realignment (`docs/requirements/practical-workflow-alignment.md`) reconciled with merged module roles in `src/Goldtech.Api/Program.cs`. Firsthand internship observations remain distinct from verified current Goldtech company policy; independent human security review remains required.

### Operator-provisioned role catalog and multi-role permissions (`WFA-03`)

The pilot identity store provisions five composable permission roles:

| Role | Scope and authority | Boundaries |
|---|---|---|
| `Requester` | Employee self-reporting, reading/closing/reopening own tickets | No manual intake for others, no unassigned queue, no technical/asset/RMA writes |
| `Technician` | Assigned ticket work (`start`, `findings`, `diagnosis`, `worklogs`, `pending`, `resolve`), manual intake for existing enabled requesters, minimized unassigned queue + atomic self-claim (`Open` unassigned only), assigned asset technical work and RMA technical assessment | Cannot assign tickets to other technicians, take over assigned tickets, or access disabled/inaccessible accounts |
| `Supervisor` | Ticket queue read, technician assignment and `InProgress → Assigned` handover, manual intake, asset/RMA technical assignment | Technical work on a ticket still requires `Technician` role and assignment |
| `AssetAdmin` | IT-restricted internal asset registration, service-tag issuance and custody management (`ADR-0003`) | Grants **no** ticket manual-intake, technician, claim, assignment or supervisor privileges by itself |
| `ServiceStaff` | External customer/retailer product intake and release/return (`ADR-0003`) | Grants **no** ticket technical-work, internal-asset admin or supervisor privileges by itself |

- **Permissions, not job positions:** Roles represent server-enforced capabilities, not job titles or organizational hierarchy. Do not add new roles solely for job titles. A hands-on IT Head or lead may hold multiple roles simultaneously (e.g., `Supervisor` + `Technician` [+ `AssetAdmin`]), with each endpoint checking the exact role and resource scope required.
- **Intern accounts:** Interns receive individually attributed, operator-provisioned, time-limited, least-privilege accounts (never shared credentials or blanket admin access). Disabling the account when the supervised period ends immediately invalidates live sessions via `Enabled` check in `SessionAuth`.
- **No free-text identity creation:** Public registration and HTTP role-management endpoints remain prohibited, and manual intake never auto-creates Identity accounts from free-text names.

### Scoped read-only directory lookups (`WFA-01`, `WFA-02`)

To support fast, accurate manual intake and assignment without exposing arbitrary account enumeration or raw user records:

- `GET /api/v1/directory/requesters` — requires `Technician`, `Supervisor`, or `AssetAdmin` (403 otherwise; `AssetAdmin` added 2026-12-14 for custody transfer). Returns a bounded, minimized list of **enabled, non-expired, activated accounts only** for manual-intake requester and custody selection.
- `GET /api/v1/directory/technicians` — requires `Supervisor` only (403 otherwise). Returns a bounded, minimized list of **enabled, non-expired, activated accounts holding the `Technician` role** for assignment and handover.
- Both endpoints exclude disabled, expired, and pending-activation accounts, omit credentials/hashes/security stamps/lockout state and unnecessary PII, and enforce authenticated session validation on every call.

---

## Account administration and assisted recovery amendment — 2026-12-14

**Basis:** Owner-authorized functional requirement (`Issue #163`, `specs/011-account-administration/spec.md`, `ACC-01`–`ACC-13`). Preserves all 2026-11-01 and 2026-12-11 decisions above except where explicitly superseded below. Independent security review and exact-head owner merge approval are required before protected-`main` integration or staging deployment.

### 1. Explicit replacement of the operator-only HTTP role/account restriction
- Historical 2026-11-01 policy prohibited all HTTP account-provisioning and role-management endpoints because only operator-provisioned pilot accounts existed.
- This amendment introduces a narrowly bounded, audited administrative HTTP boundary owned exclusively by the new composable **`AccountAdmin`** role (`ACC-01`, `ACC-06`), while **retaining operator-only control** over:
  - Creating, granting, revoking, resetting, or disabling `AccountAdmin` memberships and `IsProtected = true` operator/break-glass accounts.
  - Creating or altering `AspNetRoles` definitions (`goldtech_runtime` remains `SELECT`-only on `AspNetRoles`).
  - Database schema migrations and runtime privilege reconciliation.
- **Defense in depth & honest runtime trust boundary:** In addition to ASP.NET Core authorization policies (which block all HTTP `AccountAdmin` mutations against self, `IsProtected = true`, and `AccountAdmin` targets), three PostgreSQL `BEFORE INSERT OR UPDATE` / `DELETE` triggers (`trg_guard_account_admin_membership` on `AspNetUserRoles`, `trg_guard_protected_users` on `AspNetUsers`, and `trg_guard_protected_account_credentials` on `AccountCredentials`) block `goldtech_runtime` (`ERRCODE 42501`) from granting/revoking `AccountAdmin` or protected-user roles, creating or unprotecting `IsProtected` rows, disabling/expiring/renaming protected accounts, or inserting recovery credentials targeting protected accounts. Legitimate privileged-user login, lockout bookkeeping, password-hash upgrades, reauthentication, and self-service password change remain supported. **Remaining trust assumption:** because the modular-monolith `goldtech_runtime` principal still holds `INSERT`/`UPDATE` on `Sessions` and `PasswordHash`/`SecurityStamp` updates on `AspNetUsers`, these triggers narrow the blast radius of application bugs but do not completely isolate privileged accounts from a fully compromised `goldtech_runtime` database credential or API RCE (which would require a separate identity service/IdP outside academic-pilot scope).
- **Operator lifecycle CLI (`--provision` and `--account-op`):** Privileged `AccountAdmin` bootstrap, promotion, demotion (guarded against removing the last active `AccountAdmin`), protection toggles, and emergency password resets run strictly via operator database-owner CLI commands, atomically invalidating all prior sessions and outstanding `AccountCredentials` upon promotion or reset.

### 2. Self-service password change, assisted recovery, and single-use activation
- **Password policy (`ACC-02`):** New passwords (self-service change, activation, assisted reset, new operator provisioning) require at least **15 characters** (max 1024, NUL-rejected) with compromised/common-password screening aligned with NIST SP 800-63B-4; no arbitrary complexity rules or scheduled expiration. Existing provisioned credentials remain valid for login without forced invalidation.
- **Self-service controls (`ACC-02`, `ACC-03`):** Every authenticated user can change their own password (requiring current password verification, CSRF, rate limiting, atomic `SecurityStamp` rotation, revocation of all active sessions, and invalidation of pending recovery credentials) and invoke `POST /api/v1/auth/logout-all`.
- **Assisted recovery (`ACC-04`):** No external email/SMS provider is required. After approved out-of-band identity verification, an `AccountAdmin` (with recent reauthentication within 15 minutes, `ACC-07`) issues a high-entropy 256-bit single-use reset credential (default 20-minute expiry), displayed once (`Cache-Control: no-store`) and stored exclusively as a SHA-256 hash in `AccountCredentials` bound to `TargetUserId`, `Purpose`, and `TargetSecurityStamp`. Redemption on `/reset-password` is atomic, constant-time/non-enumerating, never auto-logs in, and never reactivates disabled or expired accounts.
- **Single-use activation (`ACC-05`):** Accounts provisioned via `POST /api/v1/accounts` start with `PendingActivation = true` and a 24-hour `activation` credential rather than administrator-chosen reusable passwords. Activation and reset purposes are strictly segregated.

### 3. Access expiry, offboarding, and audit attribution
- **Intern & temporary expiry (`ACC-09`):** `User.AccessExpiresAt` is enforced fail-closed at request time via `TimeProvider` across authentication, login, directory search, assignment targets, and credential redemption.
- **Offboarding (`ACC-10`):** Account disablement is immediate and never blocked by outstanding work, never silently reassigns tickets/assets/RMA cases, and surfaces counts-only responsibility summaries to `AccountAdmin` without leaking private technical records.
- **Audit (`ACC-11`):** `SecurityEvents` gains additive `TargetUserId`, `Result`, and non-secret `Detail` columns, recording the authenticated administrator as `ActorId` and affected employee as `TargetUserId` while preserving append-only triggers and EF guards.
- **Platform ownership (`ACC-13`):** Web owns all account administration, self-service security, activation, and recovery UI. WPF and Flutter provide only validated approved-origin Web links (never embedding credentials/tokens in URLs) and return cleanly to login upon session revocation.
