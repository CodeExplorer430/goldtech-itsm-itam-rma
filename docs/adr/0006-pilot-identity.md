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

- `GET /api/v1/directory/requesters` — requires `Technician` or `Supervisor` (403 otherwise). Returns a bounded, minimized list of **enabled accounts only** for manual-intake requester selection.
- `GET /api/v1/directory/technicians` — requires `Supervisor` only (403 otherwise). Returns a bounded, minimized list of **enabled accounts holding the `Technician` role** for assignment and handover.
- Both endpoints exclude disabled accounts, omit credentials/hashes/security stamps/lockout state and unnecessary PII, and enforce authenticated session validation on every call.
