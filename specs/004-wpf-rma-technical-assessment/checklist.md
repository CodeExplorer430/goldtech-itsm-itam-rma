# SPEC-004 — Release checklist

- [ ] Spec, permissions and acceptance reviewed (human); disposition vocabulary confirmed
- [ ] API contract merged and reviewed (published candidate 383d2df is unmerged and unapproved)
- [x] Success, invalid, unauthorized and concurrency tests (mock: `Rma*Tests`, `HttpRmaAssessmentApiTests`, `AssessmentTextCodecTests`; composed API: `RmaIntegrationTests`, Linux, synthetic accounts)
- [x] No assign/release/return controls in WPF; customer product kept separate from internal assets (reflection boundary tests in `RmaBoundaryTests`; human review still required)
- [ ] Printed report: blank paper signature fields, draft watermark, Windows print layout review
- [ ] CI pass; Windows runtime/UI validation, including layout at the 1000 px minimum width (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed)
- [ ] Docs and design mapping updated; human review; cleanup
