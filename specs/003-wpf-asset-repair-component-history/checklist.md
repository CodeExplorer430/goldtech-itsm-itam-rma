# SPEC-003 — Release checklist

- [ ] Spec, permissions and acceptance reviewed (human)
- [ ] API contract published and reviewed (asset, repair, component change, history)
- [ ] Success, invalid, unauthorized and concurrency tests (mock done against the PROPOSED contract; real backend blocked on issue #8)
- [ ] Internal asset vs customer product separation verified (ADR-0003) (client type separation mock-tested; server unverified)
- [ ] CI pass with evidence and no unresolved warnings
- [ ] Windows runtime/UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed)
- [ ] Docs and design mapping updated; human review; cleanup
