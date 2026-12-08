# SPEC-002 — Release checklist

- [ ] Spec/permissions/acceptance reviewed (human)
- [ ] API contract approved (PR #1 merged after human security review)
- [x] Success, invalid, unauthorized and concurrency tests: 78 mocked + 9 real-backend (see `apps/desktop/docs/evidence.md`)
- [x] AI tests not applicable in this slice
- [ ] CI pass with evidence and no unresolved warnings
- [ ] Docs/ADR updated
- [ ] Windows interactive UI validation performed (OUTSTANDING: `NATIVE_WINDOWS_UI_UNVERIFIED`; Wine run is experimental only)
- [x] No synthetic data fallback: demo adapters only with explicit `--demo` (composition tests)
- [ ] Human review completed
- [ ] Task resources cleaned without data loss
