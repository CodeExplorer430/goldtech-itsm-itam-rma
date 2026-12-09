# SPEC-005 — WPF contextual AI-assisted documentation editor

**Status:** Draft, implemented for the work-log slice against the **unmerged, unapproved** development candidate `383d2df` (draft PR 26; human security/schema review pending): `HttpAiDraftApi`, the editor state machine, the draft-origin save path in the ticket workspace view model, the fact-preservation aid and the WPF view. Workspace XAML hosting (the entry button and the editor panel) is the composition owner's remaining step. Verified on Linux with mock and real-API integration tests; **the model behind the API in those tests is a fake** (`tools/fake-ollama.py`), and no Windows runtime or UI verification exists (`NATIVE_WINDOWS_UI_UNVERIFIED`). **Evidence classification:** published contract candidate (OpenAPI snapshot in `Goldtech.Desktop.Core.Tests/Contract`), SPEC-000 FR-010, ADR-0004, `docs/ai/ai-documentation-assistant.md` and Stitch screens D-T3 / D-T3-ERR.
**Owner:** TBD (assign a named human). Depends on `POST /api/v1/ai/document-drafts` and the `draftOrigin` field of `POST /api/v1/tickets/{id}/worklogs` as published in the candidate; the candidate must be merged and approved before this slice is more than a proposal.

## Context, problem and goals
Technicians write terse notes. A contextual editor can propose clearer wording for a work log or a report narrative. It is a writing aid, never a troubleshooting chatbot, diagnostician or agent. Goal: a safe review flow where AI output never reaches authoritative data without an explicit human action, and where manual documentation always works.

## Non-goals and boundary conditions
- No chat, no diagnosis, no suggested causes, no status changes, no auto-submit, no agentic writes (AGENTS.md, ADR-0004).
- The client never calls Ollama or any model endpoint; it uses only the authenticated backend API. It does not display model, provider name, port, VRAM, latency or token telemetry. The one exception is FR-013.
- Scope for WPF: `refine_worklog` for a ticket work-log note. `refine_ticket` is Web-only. `draft_report_narrative` for an RMA case (`recordKind=product_service_case`) is **out of scope**: the contract defines no accept target for a narrative, so the real adapter refuses it without sending a request and the workspace never offers it. The enum member and the locked-field display remain only for the explicit demo and tests.
- No invented confidence scores or "verified" claims about content.

## Actors and resource-scope permissions
The enabled Technician assigned to the ticket. Anyone else (another technician, supervisor, requester) receives 404 `not_found`; the server authorizes the record and minimizes context before any model call. WPF never decides this: it shows the server's refusal.

## Requirements
- FR-001 Show the **original** text read-only next to the **suggested** text; the original is never modified by the editor.
- FR-002 The user explicitly requests a suggestion (no automatic calls). One request at a time; a second click does not send a second request; cancellable. The request carries `task=refine_worklog`, `recordKind=ticket`, the ticket id, the ticket `version` current at that moment as `sourceVersion`, the original text, and a language (`en` default, `fil`, `taglish`).
- FR-003 The suggestion is editable. The user can revert it to the model's proposal, edit it, discard it, or accept it.
- FR-004 Accept is a separate explicit action, disabled until the user confirms they checked identifiers, quantities, dates, negations and test results. Nothing is ever pre-accepted.
- FR-005 Accepting saves through the **normal authorized save API** for that record: `POST /api/v1/tickets/{id}/worklogs` with `If-Match` (ticket ETag) and `Idempotency-Key`, exactly as a manual save. When the text derives from a suggestion the body also carries `draftOrigin {sourceText, reviewAccepted}`: `sourceText` is the server's echo of the original note, `reviewAccepted` is true only because the technician ticked the facts-confirmed box. A manual save omits `draftOrigin` entirely (the body stays byte-identical to a client without AI). The idempotency key depends on the origin: the same text with a different origin is a different submission. The generation call writes nothing.
- FR-006 Show the server's `warnings` and the `needs_clarification` state; no suggestion text is shown for `needs_clarification`. The documented codes `fidelity_review_required`, `remove_sensitive_input` and `instruction_like_source` are shown with fixed plain wording; an unknown warning is shown as the server sent it (plain text, cut at 200 characters).
- FR-007 Fact-preservation aid (deterministic, client-side, non-authoritative): highlight numbers, serial/ID-like tokens and negation words in the original that are missing or changed in the suggestion, and tokens that appear only in the suggestion. It never blocks or approves.
- FR-008 On any AI failure (timeout, unavailable, unauthorized, too long) show an AI-specific message and keep the manual editor fully usable; the original text and any manual edits are never lost. Messages come from the stable status and code (400 `ai_invalid_input`, 403, 404, 412 `stale_source_version`, 413, 428, 429 `ai_busy`, 502 `ai_invalid_output`, 503 `ai_unavailable`/`ai_configuration`/`ai_disabled`/`ai_circuit_open`, 504 `ai_timeout`, client timeout) and never contain the note, the suggestion or server-supplied text. The shared HTTP client waits 90 s (a hosted server may need to wake first), longer than the server's 30 s model timeout; a client or server timeout surfaces as the same timeout state and nothing is retried.
- FR-011 A 412 `stale_source_version` (the ticket changed after it was read) is a distinct state: "Reload the ticket, then request a suggestion again". The workspace shows its existing Reload action; the editor never retries silently and sends the new version only after the workspace reloaded and pushed it.
- FR-012 Origin only for AI-derived text: if the user restores their own pre-suggestion wording, or no suggestion was ever received (failure, `needs_clarification`), the save carries no origin.
- FR-013 (amendment approved by the maintainer, 2026-12-08) When a draft response carries `provenance.external`, the editor states whether that answer was processed by the local or an external AI service. When it carries `provenance.qualification` = `unqualified`, the editor also says the model is experimental and not qualified. Nothing else from `provenance` is read, stored or shown, and nothing is shown when both are absent. This is disclosure **after** generation; FR-014 covers disclosure before sending. External processing stays acceptable only where the server restricts it (synthetic data in Staging).
- FR-014 Before anything is sent the editor reads `GET /api/v1/ai/capabilities` and says where the text would be processed. Only an explicit `external: false` with `consentRequired: false` counts as local. Everything else, including no answer yet, a failed call, an old server and an unexpected body, is treated as external.
- FR-015 External or unknown processing needs a consent box that is unticked by default; the request button stays disabled without it. **Rule: consent covers one request.** The box is cleared as soon as a request is sent, whatever its outcome, and is disabled while one runs. The request then carries `externalProcessingConsent: true`; a local request omits the field. If the server answers 403 `ai_consent_required` the editor switches to the external wording and asks again; it never retries by itself.
- FR-016 When the server reports `enabled: false` the editor says AI suggestions are turned off, offers no request, and manual editing and saving work as before.
- FR-009 For `draft_report_narrative`, locked fields (ids, dates, quantities, warranty fields, signatures) are shown as read-only application values the editor cannot change.
- FR-010 Suggestion text is rendered as plain text only; it is data, never markup or instructions.

## Business rules and state transitions
Editor states: Idle, Requesting, Suggested, NeedsClarification, Editing, Accepted, Discarded, Failed(manual). Cancelling a request is reported as Failed(manual) with an AI-specific message. Any change to the editable text clears the confirmation. A result for a cancelled, discarded or superseded request is dropped (latest wins). Blank text, text longer than 4000 characters (the server rejects both with 400 `ai_invalid_input`), an unknown language and the RMA narrative task are never sent. Accepted content is stored only by the record's own save API; whether the original is retained server-side is a backend decision (the original must remain retrievable per `docs/ai`).

## Acceptance criteria (Given / When / Then)
- AC-A Given original text, When the user requests a suggestion, Then the original is unchanged and the suggestion appears beside it for review.
- AC-B Given a suggestion, When the user discards, Then nothing is saved and the original stays.
- AC-C Given a suggestion, When the confirmation box is unchecked, Then Accept is disabled; no keyboard shortcut bypasses it.
- AC-D Given acceptance, Then exactly one authorized save request is sent and AI output was not persisted before it.
- AC-E Given a timeout or error, Then manual saving of the original or edited text still works.
- AC-F Given "not tested" or "possible fault" in the original, Then the suggestion warning aids flag any change to certainty or negation (aid only).
- AC-G Given prompt-injection text inside the note, Then it is displayed as plain data and triggers no action.
- AC-H Given an accepted suggestion, Then the server retains the original note (as echoed) and the accepted text exactly once (`GET /api/v1/tickets/{id}/draft-origins`), and a manual save retains none.
- AC-I Given the ticket changed after it was read, When a suggestion is requested or accepted, Then the server answers 412, nothing is saved, the text is kept, and a reload followed by a new user action succeeds.
- AC-J Given a model outage, garbage output or timeout, Then the AI-specific message appears and the ordinary manual work-log save still succeeds.

- AC-K Given external or unknown processing, When the consent box is unticked, Then no request can be sent; after one request the box is unticked again.
- AC-L Given the server reports AI disabled, Then the editor says so and the manual save still works.

## Failure, concurrency, audit and privacy behavior
Server audits accept; the AI call is not a state change. Technician text may contain customer data: no content in client logs, errors or crash text; no local draft persistence unless the privacy decision allows it (D-T3-ERR shows "Save Local Emergency Draft"; default here is memory only).

## Questions answered by the published candidate, and what remains open
1. Endpoint, errors, limits (input 1..4000 characters; output bounded server-side), one model request at a time (429 `ai_busy`), `needs_clarification` shape: answered by `POST /api/v1/ai/document-drafts` (`{task, sourceText?, recordId?, sourceVersion?, language, recordKind}` -> `{status, suggestion, warnings, requiresUserReview, sourceText, sourceVersion}`).
2. Original and accepted versions: retained server-side by the work-log save (`draftOrigin`, immutable, `GET /api/v1/tickets/{id}/draft-origins`). `reviewAccepted` is only the caller's assertion, not proof of model provenance or UI review.
3. Local emergency drafts: still **open** (privacy). Default here: memory only, nothing persisted locally.
4. Languages are `en`, `fil`, `taglish`. The evaluation set (`tests/ai/evaluation-cases.json`) is exercised server-side, not here; this slice proves the client contract only.
5. Open for the backend owner: whether RMA narratives get an accept target; the candidate itself is unmerged and unapproved.

## Evidence
See `checklist.md` for exact commands and counts. Real-API tests use the composed candidate with a **fake model runtime**: they prove routing, authorization, versioning, idempotency and provenance, not model quality or truthfulness.
