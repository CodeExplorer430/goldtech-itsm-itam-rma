# Stitch D-T3 (AI Documentation Review) and D-T3-ERR (AI Offline Fallback) to WPF mapping — spec stage

Stitch project `14363084877241650126`. D-T3 light `7e8a9f8ddea6475fa2485553d9b872e5`, dark `3c3d0f9e1cf944a6b2e5c9a93637af96`; D-T3-ERR `a6fb8930e0754b0fb51edb0452b46d46`. Screenshots reviewed; generated HTML not used.
Treated as approved on the user's instruction. **The sample text in both screens must not be used as a test oracle.**

## Defect in the design sample itself
The "AI suggested wording" adds facts absent from the technician's original note: it states that HDMI and DisplayPort tests "confirmed no signal output", labels the blink code a "memory initialization subsystem fault", and says replacement is "scheduled using verified inventory stock". That is exactly what the AI contract forbids (inventing results or diagnosis). The spec's fact-preservation aid and tests (SPEC-005 FR-007, `tests/ai/evaluation-cases.json`) exist for this.

## D-T3 mapping
| Design element | Intended WPF | Status / gap |
|---|---|---|
| Header, governance banner ("only reformats; does not diagnose or auto-submit; verify facts") | static notice above the editor | Planned; wording kept, it matches the contract |
| In-memory inference active, ISO-27001 logging, engine, latency, VRAM, context tokens, air-gapped status | none | **Not implemented**: the client must not know or show the model runtime; unverified compliance claims are not made |
| Original Technician Draft: read-only, "Locked", counts | read-only text pane with counts | Planned |
| AI Suggested Wording: editable, Revert to Proposal | editable pane + revert | Planned |
| "Confidence 99.4% factual alignment", "Telemetry verified", "factual terms mapped 4/4", entity checkpoints "verified against Dell codebook" | none | **Rejected**: invented, unverifiable truthfulness claims. JSON/schema checks do not prove truth |
| Confirmation checkbox "I confirm all serial tags, error codes and test outcomes..." | Accept gate (SPEC-005 FR-004) | Planned |
| Discard (Esc), Edit Directly (F2), Accept and Append to Service Log (Enter, disabled until confirmed) | explicit commands; Enter must not bypass the gate | Planned; the accept target is the normal work-log save |
| Fact-check aid | deterministic highlights of changed numbers, ids, negations (FR-007) | New: replaces the invented confidence UI with a verifiable aid |

## D-T3-ERR mapping
| Design element | Intended WPF | Status / gap |
|---|---|---|
| "Air-gapped engine offline", port 11434, CUDA/VRAM error, Restart Daemon, Retry Local Connection, telemetry log | AI-specific unavailable message and a Retry button | Port, GPU error text and daemon control **not shown/offered**: client has no model access and must not leak infrastructure details |
| "Mandatory uninterrupted workflow": logging never halts for AI downtime | manual editor stays fully usable (FR-008) | Planned; core requirement |
| Structured manual service entry with phrase snippets | optional later: static client-side snippets | Deferred; snippet content needs business approval |
| Quick bench telemetry appends (12V rail, CPU VRM, BIOS) | none | Hardware integration unspecified; would insert unverified measurements |
| Manual technical fact checklist pre-ticked "4 of 4 verified" | unchecked, technician-controlled confirmations | Pre-ticked state is rejected |
| Save Local Emergency Draft (Ctrl+S) | none by default | Open privacy question (SPEC-005 Q3): memory only unless approved |
| Discard Entry (Esc), Accept Manual Note and Append (Ctrl+Enter) | same explicit commands | Planned |

Reused patterns: card style and tokens, ETag/idempotency from SPEC-002. The AI editor is a contextual panel in the workspace, not a chat window. Dark variant deferred.
