# SPEC-004 — Release checklist

- [ ] Spec, permissions and acceptance reviewed (human); disposition vocabulary confirmed
- [ ] API contract published and reviewed (case read, assessment, history)
- [ ] Success, invalid, unauthorized and concurrency tests (mock done: `Rma*Tests`; real backend blocked on issue #9)
- [x] No release/return controls in WPF; customer product kept separate from internal assets (reflection boundary tests in `RmaBoundaryTests`; human review still required)
- [ ] Printed report: blank paper signature fields, draft watermark, Windows print layout review
- [ ] CI pass; Windows runtime/UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed)
- [ ] Docs and design mapping updated; human review; cleanup
