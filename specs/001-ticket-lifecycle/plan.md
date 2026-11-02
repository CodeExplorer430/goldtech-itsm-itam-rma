# SPEC-001 implementation plan

Approved pilot design is defined by `spec.md` and ADR-0006/ADR-0007; contracts are published under `docs/api/`. Keep the ASP.NET Core modular monolith and PostgreSQL as the sole source of truth.

1. Repair SDK/package compatibility and reproducible verification. Add explicit migrations, process liveness and database/schema readiness.
2. Implement Identity-backed accounts, operator provisioning and revocable fixed-expiry sessions. Add secure cookie/CSRF support, native opaque tokens, lockout and sanitized failures.
3. Implement ticket persistence, actor/resource checks, lifecycle commands, original text and append-only audit/history. Enforce ETags, transactional idempotency and input bounds.
4. Enforce the Nov2 invariant: assigned InProgress technicians save findings and evidence-backed diagnosis revisions; resolution needs a current-cycle saved diagnosis. Reopening increments cycle and invalidates its current verification without erasing history.
5. Publish OpenAPI, fixtures and integration guidance before client teams consume endpoints. Check generated contract drift.
6. Prove behavior against real PostgreSQL, including negative authorization, concurrent writes, retries, transaction rollback and unavailable database.
7. Record exact local/CI evidence and open a review PR. Human approval precedes auth/schema merge; clients remain separately owned.

No production deployment, automatic migration on startup, legacy import, client screen implementation or AI generation is part of this slice.

Freeze canonical statuses/sources and publish compatibility mappings before client coordination. Manual intake extends to Technician and Supervisor for an existing enabled requester without extending read/assignment scope. Run the API with a nonowner database login; reserve migration/DDL authority for the operator.
