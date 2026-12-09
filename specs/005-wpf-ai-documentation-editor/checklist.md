# SPEC-005 — Release checklist

Evidence date: 2026-11-05. Host: Linux, .NET SDK 10, `EnableWindowsTargeting=true`. Contract: development candidate `383d2df` (draft PR 26), **unmerged and unapproved**.

- [ ] Spec, permissions and acceptance reviewed (human); privacy decision on local drafts (default: memory only)
- [ ] Draft endpoint and the `draftOrigin` field merged and approved by the backend owner (security/schema review pending)
- [x] Tests (Mock): no persistence before accept, confirm gate, discard, failure keeps manual path, injection shown as data, fact hints, double click, cancel, latest-wins, needs_clarification, unavailable capability (`dotnet test Goldtech.Desktop.Core.Tests -c Release`, GOLDTECH_* unset: 268 passed, 0 failed, 25 skipped of 293; 25 skipped = integration without environment)
- [x] Adapter tests with the contract-checking stub (`HttpAiDraftApiTests`, 39): exact route and body, language default, every documented status (400/401/403/404/412/413/428/429/502/503/504) to kind and code, malformed bodies, client timeout, blank/oversize/language/RMA never sent, no credentials added by the adapter
- [x] Draft-origin save path (`HttpTicketApiTests`, `AiDraftProvenanceTests`, `TicketDetailAiEditorTests`): manual body byte-identical (`{"text":...}`), origin only for AI-derived text, server echo used, idempotency key depends on origin, 412 handling, busy guard, one write
- [x] Real-API integration with a **fake model runtime** (`AiDraftIntegrationTests`, label `Model=FakeOllama`): `flock it.lock dotnet test ... --filter "FullyQualifiedName~AiDraftIntegrationTests"` with `GOLDTECH_IT_SLOW=1`: 14 passed, 0 failed, 0 skipped (13 passed, 1 skipped without `GOLDTECH_IT_SLOW`). `--filter "Kind=Integration"`: 24 passed, 0 failed, 1 skipped. Covers Taglish accept and retention exactly once, edited accept, stale source version (412) and stale accept (412) with nothing saved, outage keeps manual save, garbage, needs_clarification (fidelity, instruction-like, credentials), 404 for other technician/supervisor/requester, 428 and the 4000 limit, slow model timeout
- [ ] AI evaluation cases (`tests/ai/evaluation-cases.json`) exercised server-side; **no real model was used anywhere in this client slice**
- [x] No model/telemetry display, no confidence score, no diagnosis, no auto-submit (view and view model; the fake-model tests do not weaken this)
- [ ] CI pass; Windows runtime/UI validation (`NATIVE_WINDOWS_UI_UNVERIFIED` until performed); workspace XAML hosting (entry button, editor panel, template merge) by the composition owner
- [x] Docs and design mapping updated (`apps/desktop/docs/design-ai-documentation.md`, `contract-mapping.md` decisions followed); human review; cleanup

## Consent before sending (FR-014..016), 2026-12-09, Linux

- [x] Mock tests `AiDraftConsentTests` (20 of 21 failed first against empty stubs; the "no field without consent" case is a guard): unknown, failed, unanswered and external all need an unticked box; one request per tick; local needs none; disabled state keeps manual save; server `ai_consent_required` asks again without retry; capability parsing; consent on the wire only when given
- [x] Review follow-up: the box is disabled while a request runs (failed first). `dotnet test ... --filter 'Kind!=Integration'`: 936 passed, 0 failed, 0 skipped. `python3 scripts/verify-desktop-integration.py .`: 48 passed against the in-tree API with the fake model
- [ ] Windows: consent box layout, keyboard and Narrator behaviour (not run; the demo reports local processing, so the smoke run never shows the box)
