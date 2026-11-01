# SPEC-001 delivery checklist

- [x] Record user-approved pilot identity, roles and lifecycle defaults; distinguish client validation.
- [x] Describe actor/resource boundaries and acceptance scenarios.
- [x] Publish generated OpenAPI and synthetic request/response fixtures matching implementation.
- [x] Implement explicit PostgreSQL migrations, liveness and readiness.
- [x] Implement account provisioning, fixed-expiry sessions, CSRF and revocation.
- [x] Implement ticket creation, scoped retrieval and lifecycle commands.
- [x] Implement ETags, transactional idempotency, audit and original text preservation.
- [x] Run authorization, concurrency, retry, migration and failure tests against PostgreSQL.
- [x] Record Nov2 user-approved diagnosis invariant, canonical contract and manual-intake boundaries.
- [ ] Implement findings, evidence-backed diagnosis revisions, work cycles and resolution gate.
- [ ] Verify legacy resolution fails without current-cycle diagnosis; verify reopen invalidation and historical retention.
- [ ] Verify runtime database role cannot change schema or mutate immutable history.
- [ ] Record exact build/test/security/CI evidence; inspect complete diff.
- [ ] Obtain independent human technical review before auth/schema merge.
- [ ] Coordinate web/WPF typed contract consumption without editing client-owned paths.
- [ ] Execute cross-platform AC-01 with client owners; record evidence separately.
