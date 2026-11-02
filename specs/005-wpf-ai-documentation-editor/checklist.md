# SPEC-005 — Release checklist

- [ ] Spec, permissions and acceptance reviewed (human); privacy decision on local drafts
- [ ] Draft endpoint published and reviewed (limits, errors, needs_clarification)
- [x] Tests (Mock, demo/scripted ports only): no persistence before accept, confirm gate, discard, failure keeps manual path, injection shown as data, fact hints, double click, cancel, latest-wins, needs_clarification, unavailable capability
- [ ] AI evaluation cases (`tests/ai/evaluation-cases.json`) exercised server-side
- [ ] No model/telemetry display, no confidence score, no diagnosis, no auto-submit
- [ ] CI pass; Windows runtime/UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed)
- [ ] Docs and design mapping updated; human review; cleanup
