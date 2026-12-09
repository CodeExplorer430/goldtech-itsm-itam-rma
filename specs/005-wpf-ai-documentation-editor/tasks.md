# SPEC-005 — Exclusive task ownership

| Task | Owner | Allowed paths | Dependencies | Tests | Status |
|---|---|---|---|---|---|
| T001 Contract request for the draft endpoint | WPF agent -> backend owner | GitHub issue | none | n/a | Answered by the candidate `383d2df` (unmerged, unapproved) |
| T002 Port, models, fact-hint helper, `HttpAiDraftApi`, `AiDraftServices` | WPF agent | `apps/desktop/Goldtech.Desktop.Core/AiDraft/` | T001 published | Core.Tests | Done (Mock adapter tests with the contract-checking stub; Integration against the composed API with a fake model) |
| T003 Editor view-model state machine, language, record version, draft origin | WPF agent | `apps/desktop/Goldtech.Desktop.Core/AiDraft/` | T002 | Core.Tests | Done (Mock tests) |
| T004 Dual-pane view per D-T3 / D-T3-ERR | WPF agent | `apps/desktop/Goldtech.Desktop/Views/AiDraft/` | T003 | Windows CI build, smoke | Written, language selector and accessibility fixes added; Linux cross-target compile only, `NATIVE_WINDOWS_UI_UNVERIFIED` |
| T005a Accept = ordinary work-log write with `draftOrigin` | WPF agent | `ITicketApi`, `HttpTicketApi`, `DemoTicketApi`, `TicketDetailViewModel` | T002 | Core.Tests, real API | Done (Mock + Integration with fake model) |
| T005b Workspace and composition wiring | Lead (workspace/composition owner) | `WorkbenchServices`, `WorkspacePage.xaml`, template dictionary | T005a | Core.Tests, Windows smoke | Open: register `AiDraftServices`, set the `AiDraft` capability from it, add the entry button and a `ContentControl` bound to `AiEditor` |
| T006 Show the processing destination before sending, per-request consent, server-disabled state (FR-014..016) | WPF agent | `apps/desktop/` | SPEC-006 capabilities route | Core.Tests, composed integration (fake model) | Done on Linux; Windows UI of the consent box unverified |
