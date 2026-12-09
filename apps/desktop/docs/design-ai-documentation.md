# Stitch D-T3 (AI Documentation Review) and D-T3-ERR (AI Offline Fallback) to WPF mapping — real adapter and accept path implemented; workspace hosting pending

Stitch project `14363084877241650126`. D-T3 light `7e8a9f8ddea6475fa2485553d9b872e5`, dark `3c3d0f9e1cf944a6b2e5c9a93637af96`; D-T3-ERR `a6fb8930e0754b0fb51edb0452b46d46`. Screenshots reviewed; generated HTML not used.
Treated as approved on the user's instruction. **The sample text in both screens must not be used as a test oracle.**

## Defect in the design sample itself
The "AI suggested wording" adds facts absent from the technician's original note: it states that HDMI and DisplayPort tests "confirmed no signal output", labels the blink code a "memory initialization subsystem fault", and says replacement is "scheduled using verified inventory stock". That is exactly what the AI contract forbids (inventing results or diagnosis). The spec's fact-preservation aid and tests (SPEC-005 FR-007, `tests/ai/evaluation-cases.json`) exist for this.

## D-T3 mapping
| Design element | Intended WPF | Status / gap |
|---|---|---|
| Header, governance banner ("only reformats; does not diagnose or auto-submit; verify facts") | static notice above the editor | Implemented in `Views/AiDraft/AiDraftEditorView.xaml` |
| (not in the design) Language of the note | `ComboBox` English / Filipino / Taglish, sent as `en` / `fil` / `taglish` | Added: the contract requires a language; default English |
| In-memory inference active, ISO-27001 logging, engine, latency, VRAM, context tokens, air-gapped status | none | **Not implemented**: the client must not know or show the model runtime; unverified compliance claims are not made |
| Original Technician Draft: read-only, "Locked", counts | read-only text pane | Implemented (counts deferred) |
| AI Suggested Wording: editable, Revert to Proposal | editable pane + revert, plus "Back to my text" for manual edits made before the suggestion | Implemented |
| "Confidence 99.4% factual alignment", "Telemetry verified", "factual terms mapped 4/4", entity checkpoints "verified against Dell codebook" | none | **Rejected**: invented, unverifiable truthfulness claims. JSON/schema checks do not prove truth |
| Confirmation checkbox "I confirm all serial tags, error codes and test outcomes..." | Accept gate (SPEC-005 FR-004); unchecked on every text change | Implemented |
| Discard (Esc), Edit Directly (F2), Accept and Append to Service Log (Enter, disabled until confirmed) | explicit commands; Ctrl+Enter bound to Accept and gated by the same check; Esc and F2 not bound (avoid accidental discard) | Implemented; the accept target is the ticket workspace's ordinary work-log write with `draftOrigin` (server-echoed original, `reviewAccepted` from the checkbox) |
| "Suggestion changed since ..." (not designed) | AI-specific 412 state: "The ticket changed since you opened it. Reload the ticket, then request a suggestion again." plus the workspace's existing Reload action | Added; the editor never retries silently |
| Fact-check aid | deterministic list of changed numbers, ids, negations, uncertainty and certainty words (FR-007), English + common Taglish | Implemented (`FactPreservation`), aid only |

## D-T3-ERR mapping
| Design element | Intended WPF | Status / gap |
|---|---|---|
| "Air-gapped engine offline", port 11434, CUDA/VRAM error, Restart Daemon, Retry Local Connection, telemetry log | AI-specific message; "Suggest clearer wording" acts as retry | Implemented; port, GPU error text and daemon control **not shown/offered** |
| "Mandatory uninterrupted workflow": logging never halts for AI downtime | manual editor stays fully usable (FR-008) | Implemented and tested (Mock) |
| Structured manual service entry with phrase snippets | optional later: static client-side snippets | Deferred; snippet content needs business approval |
| Quick bench telemetry appends (12V rail, CPU VRM, BIOS) | none | Hardware integration unspecified; would insert unverified measurements |
| Manual technical fact checklist pre-ticked "4 of 4 verified" | one unchecked, technician-controlled confirmation | Implemented; pre-ticked state is rejected |
| Save Local Emergency Draft (Ctrl+S) | none by default | Open privacy question (SPEC-005 Q3): memory only unless approved |
| Discard Entry (Esc), Accept Manual Note and Append (Ctrl+Enter) | same explicit commands (Accept, Discard) | Implemented |

Reused patterns: card style and tokens, ETag and idempotency from SPEC-002. The AI editor is a contextual panel in the workspace, not a chat window. Dark variant deferred.

Accessibility and layout rules applied to this view: colour tokens through `DynamicResource`; every button's automation name contains its visible text; the status, AI message and save error text blocks are live regions; the two text panes are star columns with a minimum width and the button rows wrap, for the 1000 px minimum window width.

Evidence: Linux cross-target build, Core.Tests (Mock) and real-API integration tests (Kind=Integration) against the composed candidate `383d2df` whose model runtime is a **fake** (`tools/fake-ollama.py`): they prove the client/API contract, authorization, versioning and provenance, not model quality. The view model hosting is `TicketDetailViewModel.AiEditor`; the entry button and the editor panel in `WorkspacePage.xaml` and the `AiDraftTemplates.xaml` merge are the composition owner's step, so the view has not been run on Windows (`NATIVE_WINDOWS_UI_UNVERIFIED`). Timeout note: the shared HTTP client waits 90 s while the server allows about 30 s for the model; a client or server timeout ends in the same state, nothing is retried, and manual saving is unaffected.
