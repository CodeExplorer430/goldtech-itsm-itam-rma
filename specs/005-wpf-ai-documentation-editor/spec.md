# SPEC-005 — WPF contextual AI-assisted documentation editor

**Status:** Draft, partially implemented: application layer + demo fixtures (proposed port, state machine, fact-preservation aid, WPF view); HTTP adapter blocked on issue #10. Not integrated into the ticket workspace yet; no backend or Windows runtime verification. **Evidence classification:** proposed design from SPEC-000 FR-010, ADR-0004, `docs/ai/ai-documentation-assistant.md` (proposed) and Stitch screens D-T3 / D-T3-ERR.
**Owner:** TBD (assign a named human). Depends on `POST /api/v1/ai/document-drafts`, which is **not** in `docs/api/openapi-v1.json` @ `50c4a29`.

## Context, problem and goals
Technicians write terse notes. A contextual editor can propose clearer wording for a work log or a report narrative. It is a writing aid, never a troubleshooting chatbot, diagnostician or agent. Goal: a safe review flow where AI output never reaches authoritative data without an explicit human action, and where manual documentation always works.

## Non-goals and boundary conditions
- No chat, no diagnosis, no suggested causes, no status changes, no auto-submit, no agentic writes (AGENTS.md, ADR-0004).
- The client never calls Ollama or any model endpoint; it uses only the authenticated backend API. It does not display model, port, VRAM, latency or token telemetry.
- Scope for WPF: `refine_worklog` and `draft_report_narrative`. `refine_ticket` is Web-only.
- No invented confidence scores or "verified" claims about content.

## Actors and resource-scope permissions
Technician with access to the target ticket or case. The server authorizes the record and minimizes context before any model call.

## Requirements
- FR-001 Show the **original** text read-only next to the **suggested** text; the original is never modified by the editor.
- FR-002 The user explicitly requests a suggestion (no automatic calls). One request at a time; a second click does not send a second request; cancellable.
- FR-003 The suggestion is editable. The user can revert it to the model's proposal, edit it, discard it, or accept it.
- FR-004 Accept is a separate explicit action, disabled until the user confirms they checked identifiers, quantities, dates, negations and test results. Nothing is ever pre-accepted.
- FR-005 Accepting saves through the **normal authorized save API** for that record (for example the work-log command with ETag and idempotency key); the generation call writes nothing.
- FR-006 Show the server's `warnings` and the `needs_clarification` state; no suggestion text is shown for `needs_clarification`.
- FR-007 Fact-preservation aid (deterministic, client-side, non-authoritative): highlight numbers, serial/ID-like tokens and negation words in the original that are missing or changed in the suggestion, and tokens that appear only in the suggestion. It never blocks or approves.
- FR-008 On any AI failure (timeout, unavailable, unauthorized, too long) show an AI-specific message and keep the manual editor fully usable; the original text and any manual edits are never lost.
- FR-009 For `draft_report_narrative`, locked fields (ids, dates, quantities, warranty fields, signatures) are shown as read-only application values the editor cannot change.
- FR-010 Suggestion text is rendered as plain text only; it is data, never markup or instructions.

## Business rules and state transitions
Editor states: Idle, Requesting, Suggested, NeedsClarification, Editing, Accepted, Discarded, Failed(manual). Cancelling a request is reported as Failed(manual) with an AI-specific message. Any change to the editable text clears the confirmation. A result for a cancelled, discarded or superseded request is dropped (latest wins). Text longer than the proposed client bound (4000 characters, to be replaced by the published limit) is never sent. Accepted content is stored only by the record's own save API; whether the original is retained server-side is a backend decision (the original must remain retrievable per `docs/ai`).

## Acceptance criteria (Given / When / Then)
- AC-A Given original text, When the user requests a suggestion, Then the original is unchanged and the suggestion appears beside it for review.
- AC-B Given a suggestion, When the user discards, Then nothing is saved and the original stays.
- AC-C Given a suggestion, When the confirmation box is unchecked, Then Accept is disabled; no keyboard shortcut bypasses it.
- AC-D Given acceptance, Then exactly one authorized save request is sent and AI output was not persisted before it.
- AC-E Given a timeout or error, Then manual saving of the original or edited text still works.
- AC-F Given "not tested" or "possible fault" in the original, Then the suggestion warning aids flag any change to certainty or negation (aid only).
- AC-G Given prompt-injection text inside the note, Then it is displayed as plain data and triggers no action.

## Failure, concurrency, audit and privacy behavior
Server audits accept; the AI call is not a state change. Technician text may contain customer data: no content in client logs, errors or crash text; no local draft persistence unless the privacy decision allows it (D-T3-ERR shows "Save Local Emergency Draft"; default here is memory only).

## Unanswered questions / explicit assumptions
1. Endpoint, error codes, length limits, rate limits and `needs_clarification` shape (proposed: `POST /api/v1/ai/document-drafts` with `{task, recordId?, sourceText, language?}`).
2. Where the original and accepted versions are stored and audited.
3. Whether local emergency drafts are permitted (privacy).
4. Languages (Taglish) and the evaluation set (`tests/ai/evaluation-cases.json`). Contract request: see the linked issue.
