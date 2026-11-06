# ADR-0006 — Local academic pilot identity and session authority

**Date:** 2026-11-01
**Status:** User-approved development design; independent security review required before merge; not verified Goldtech policy.

## Context

No organization identity provider is configured. The user selected local pilot accounts rather than an unconfigured OIDC integration. Web and native clients require authenticated API access; PostgreSQL remains inaccessible to clients.

## Decision

Use ASP.NET Core Identity for password hashing, lockout and user management. Accounts and roles are provisioned by an operator; expose no public registration or role-management endpoint. Pilot roles are Requester, Technician and Supervisor. Apply record-scoped permissions on every API operation.

Use Secure/HttpOnly web cookies with CSRF validation and revocable opaque bearer sessions for native clients. Sessions expire after eight hours without sliding extension; expiry requires login again. Store native token secrets as hashes. Revoke on logout, account disablement and password/security-stamp changes; read current account/permission state server-side. Session creation/removal and corresponding login/logout security events commit together. Security history is append-only in application checks and PostgreSQL triggers. Login failures are generic and rate-limited; credentials and tokens must never enter application logs.

This is a first-party pilot session mechanism, not a public OAuth/OIDC authorization server. An eventual organization-provider migration needs a separate compatibility/security ADR and human review.

## Consequences

Every authenticated request depends on authoritative session/account validation, favoring immediate revocation over stateless scaling. Browser integration should use a same-origin HTTPS deployment and CSRF token retrieval. Native clients must store tokens in platform-protected storage and discard them on logout/expiry. No production identity, privacy retention or deployment acceptance is inferred.
