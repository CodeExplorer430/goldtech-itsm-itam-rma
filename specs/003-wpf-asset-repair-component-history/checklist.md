# SPEC-003 — Release checklist

- [ ] Spec, permissions and acceptance reviewed (human)
- [ ] API contract reviewed and merged by the backend owner (asset registry, technical history, technical report are still the unreviewed candidate `383d2df`)
- [x] Success, invalid, unauthorized and concurrency tests (contract-checked adapter tests, view-model tests, composed-API integration tests for this candidate; see the work-package report for counts)
- [x] Internal asset vs customer product separation (client: `InternalAssetId` is the only asset key; server: asset routes have no product concept)
- [ ] CI pass with evidence and no unresolved warnings
- [ ] Windows runtime/UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed)
- [ ] Docs and design mapping updated; human review; cleanup
