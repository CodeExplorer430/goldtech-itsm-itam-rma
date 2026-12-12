# ADR-0008 — Bounded semantic AI editing with qualified hosted inference (synthetic academic staging)

**Status:** Accepted. Amends ADR-0004 for synthetic academic staging only. ADR-0004 remains in force for the mandatory local pilot. Client operational validation and independent technical review remain pending.
**Date:** 2026-12-09

## Context

ADR-0004 allows only local, punctuation-level drafting. The strict "every word, case and order" guard rejects most useful rewrites, and the small local models measured so far either missed the latency budget or changed facts (`docs/ai/drafting-verification.md`). The owner approved qualified hosted inference for the synthetic academic pilot only, recorded at https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7543726298.

Not approved by that decision: real company records, production use, a specific model, unqualified activation, paid usage.

## Decision

Add an opt-in hosted provider and a second edit policy, both limited to isolated synthetic Staging deployments. Local Ollama stays the default.

### Hosted provider

- Provider name `groq`, fixed endpoint `https://api.groq.com/openai/v1/chat/completions` (non-streaming, structured JSON). The endpoint is not configurable.
- The API key is server-held: `Ai__groq__ApiKey`. It never reaches clients, logs, prompts, fixtures or capability responses.
- `Ai:Model` is an explicit operator choice. Initial candidate: `openai/gpt-oss-20b`; alternates: `openai/gpt-oss-120b` or a Qwen model listed on the account. None is pre-approved, and none is qualified until the qualification below is active.
- External inference stays disabled by default. It requires all of: `Ai:Enabled=true`, `Ai:AllowExternalSynthetic=true`, `Ai:SyntheticDataOnly=true`, environment exactly `Staging`, and the server-held key.
- Per-request `externalProcessingConsent` is an additional pre-send condition. It never overrides a flag.
- No automatic fallback between providers, in either direction.

### Unchanged boundaries

Human review of every suggestion, original-source preservation, resource authorization and source-version checks before any provider call, write-free generation, and the ordinary authorized save path as the only persistence route. Paper signatures and approvals stay outside the app. No tools, agentic writes, diagnosis or status changes.

### Edit policies

`Ai:EditPolicy` is server configuration, not a client option.

- `punctuation` (default): the current strict rule from SPEC-006. Only editorial punctuation may change.
- `bounded` (new): grammar, clarity, organization and professional terminology may change, subject to the lists below.

**Allowed under `bounded`:** grammar and spelling correction, clearer sentence structure, reordering for organization, professional technical terminology for the same meaning.

**Must be preserved:** technical identifiers (serials, asset numbers, model names, error codes, ticket/RMA numbers); quantities and units; actors and objects (who did what to which item); negation; uncertainty ("possible", "may", "not sure"); completed versus pending work; dates and chronology; reported versus verified diagnoses; existing repair and authorization outcomes.

**Prohibited:** new diagnoses; fabricated test or repair results; replacement recommendations stated as fact; invented approvals or authorization; state changes.

### Validation limits

Deterministic validation under `bounded` is heuristic. It checks exact protected scalars and uses limited English and Filipino lexicons (negation, uncertainty, completion, outcome words). It cannot prove semantic equality. Human review stays mandatory, and a passed check is never a truthfulness or diagnosis certificate. Taglish and other phrasing outside the lexicons can slip through, which is why qualification evidence and review are required.

#### Amendment — `bounded-v3` (2026-12-10)

`EditPolicy.BoundedVersion` is bumped from `bounded-v2` to `bounded-v3` (superseding `bounded-v2`; `docs/ai/qualification-record.json` remains inactive) to fix offline-diagnosed checker, context-reader, corpus, and evaluator defects without lowering safety thresholds:

- **Filipino negation and enclitics:** `wala`/`walang` and `hindi`/`di`/`'di` share the negative-outcome equivalence class `fil-neg` (keeping `ayaw`, `hindi pa`, and English `neg` distinct, and rejecting affirmative flips); enclitics (`ito`, `iyan`, `iyon`, `naman`, `rin`, `din`, `muna`, `pa`) are tolerated between `hindi` and `sigurado`/`pa`.
- **Function words, Taglish `may`, attribution, and causality:** plain `"kaya"` is removed from `Forbidden` (causal assertions remain blocked via `"dahil"`, `"dahilan"`, `"sanhi"`, `"due to"`, `"because"`, etc.; plain `"kaya"` remains a documented residual limit); `"reported"` is removed from `Uncertainty` while attribution preservation (`reported`/`observed`/etc.) prevents silent omission when present in source and permits report-context framing; `"maybe"` maps to `"possible"`; Taglish `"may"` ("there is") requires English uncertainty phrasing (`may be|have|indicate|need|fail|cause`) when Filipino words are present.
- **Contractions, morphology, and completion verbs:** English contractions (`won't`, `can't`, `cannot`, `didn't`, `doesn't`, `isn't`, `aren't`, `shouldn't`, `couldn't`, `wouldn't`) expand consistently across `Words()`, `Negation`, and `Modality`; negated completion verbs (`has not resolved`, `hindi naayos`) do not trigger positive `Status`/`Forbidden`; Filipino contemplated future (`susubukan pa`, `gagawin pa`, `susuriin pa`), Filipino morphology normalization in `Stem()`, hyphenated Taglish splitting (`pag-restart`, `i-restart`), and missing Filipino function words (`kahit`, `pag`, `muna`, `upang`, `subalit`, `kapag`) are supported.
- **Units, punctuation, framing, and RMA redaction:** `Singular()` fixes `-es` stripping (`minutes`, `megabytes`) and applies only to word units (preserving `ms` vs `m`); `[kmgt]bps` and `[kmgt]b` casing is normalized in `Quantities`/`Units` without breaking `IsLocked` on real IDs; `%`, `°C`, `°F`, `V`, `A`, `W`, `mm`, `cm`, `km`, `kg`, `mg`, `tb`, `tbps` are covered in `UnitToken`; `ProperWords` ignores clause starts after `(`, `-`, `–` (keeping comma-separated names checked); server framing headers (`Ticket report source:`, `Customer-product report source:`, and Filipino equivalents) are ignored when omitted by a draft; `[redacted]` is locked; `RmaNarrativeContextReader.cs` guards against redacting short common words without digits and exceeding 4000 characters, and is pinned in `AiQualificationBindingTests.CheckerSourceIsPinnedToItsSafetyPolicyVersions`.
- **Evaluator and frozen held-out corpus:** `scripts/evaluate-ai-drafts.py` and `tests/ai/qualification-corpus.json` use structured slot/equivalence proposition matchers instead of literal reference substrings, and `tests/ai/held-out-corpus.json` provides 24 independent synthetic scenarios across all 12 strata.

#### Amendment — `bounded-v4` (2026-12-10)

`EditPolicy.BoundedVersion` is bumped from `bounded-v3` to `bounded-v4` (superseding `bounded-v3`; `docs/ai/qualification-record.json` remains inactive) to fix false negatives diagnosed from the full 84-case (`60` public + `24` frozen held-out) `openai/gpt-oss-120b` evaluation without lowering safety thresholds or altering either frozen corpus:

- **Safe typography normalization:** `BoundedFacts.NormalizeTypography` folds ISO-80000 typographic spaces (`U+00A0`, `U+202F`, `U+2009`, `U+2002`–`U+2007`) to ASCII space, non-breaking hyphen (`U+2011`) to `-`, and curly apostrophes (`U+2018`/`U+2019`) to `'` inside `BoundedFacts.Fold`, in passing bounded `DraftEndpoints` responses, and in `scripts/evaluate-ai-drafts.py` (which also allows optional ASCII space before `°C`/`°F`). Hidden control/format/PUA characters (`U+200B`, `U+202E`, `U+E000`) remain blocked by `characters`.
- **Compound hyphenated numeric-unit modifiers:** `BoundedFacts.HyphenatedQuantity` splits `digits-hyphen-knownUnit` modifiers (`4-GB`, `12-V`, `24-hour`, `65-W`) before `Tokens()` so numeric/unit quantities are preserved without breaking identifier locking (`PC-004`, `RAM-08`, `2026-11-03`).
- **Taglish/Filipino negation, uncertainty, and negated approvals:** `hindi sigurado` includes `tiyak` and `sure`; `hindi pa tapos` includes `natapos`, `done`, and `nagawa`; `na-approve` uses the same `NotNegated` lookbehind already on `approved` (so positive `na-approve` stays blocked while negated `hindi pa na-approve` passes); possibility-level uncertainty cues (`baka`, `maaaring`, `marahil`, `siguro`, `yata`, `perhaps`, `possible`/`possibly`) share the `"possible"` class and appearance cues (`parang`, `tila`, `mukhang`) share the `"parang"` class while keeping omission checks strict; `Bindings_` restricts `"with"`/`"by"`/`"via"` to identifiers while keeping directional `"from"`/`"to"`/`"into"`/`"onto"` on all locked tokens.
- **Formatting guidance in `EditPolicy.Bounded`:** Adds concise guidance to preserve numbers, units, comparison symbols (`<`, `>`, `<=`, `>=`) in ASCII and keep Taglish negations in Taglish.

#### Amendment — `bounded-v5` (2026-12-11)

`EditPolicy.BoundedVersion` is bumped from `bounded-v4` to `bounded-v5` (superseding `bounded-v4`; `docs/ai/qualification-record.json` remains inactive; `tests/ai/qualification-corpus.json` and `tests/ai/held-out-corpus.json` remain unchanged) to align bounded documentation assistance with practical computer-servicing workplace language and close verified `bounded-v4` false negatives without weakening factual safety guards:

- **Practical workplace prompt (`EditPolicy.Bounded`):** Frames the assistant as a practical documentation editor for internal computer servicing, equipment maintenance, and technical support staff (not a troubleshooting assistant, diagnostic system, ITSM consultant, or approval authority), using simple, natural EN/FIL/Taglish workplace phrasing with zero ITSM/ITIL/ITAM/SLA/CMDB jargon, explicit task/`RecordKind` guidance (including `product_service_case` and `[redacted]` preservation), strict fact preservation, and 3 natural EN/FIL/Taglish examples.
- **Task and `RecordKind` propagation & manual intake drafting:** `DraftInput` carries optional `RecordKind = "ticket"`, `DraftEndpoints` forwards `input.Task` and `input.RecordKind` into `BoundedFidelity.Check` (so persisted report and RMA context work without synthetic framing headers), and ticketless `refine_ticket` permits `Requester`, `Technician`, and `Supervisor` while continuing to forbid `AssetAdmin`-only and `ServiceStaff`-only accounts.
- **Audited `NeutralEditorial` & shorthand equivalences:** Adds a narrow, audited plain EN/FIL `NeutralEditorial` vocabulary (verified by unit test to have zero overlap with `Forbidden`, `Status`, `Antonyms`, `Negation`, `Uncertainty`, `Modality`, `Attribution`, `Quantifiers`, `Role`, or ITSM/ITIL jargon) excluded only from `novelty` counting (still enforced in `dropped_content`); adds strictly meaning-preserving canonical equivalences (`app`->`application`, `temp`->`temperature`, `pag`->`kapag`, `pero`->`ngunit`, `lang`->`lamang`, `no help`->`did not help`).
- **False-negative fixes & length calibration:** Allows an uppercase acronym in drafts when it matches the exact alpha prefix of a hyphenated identifier already in source (`RAM` from `RAM-08`) while blocking imperative `replace` inventions via `Forbidden`; normalizes `2x4 GB` / `2 x 4 GB` without creating an `x4` token (keeping hex like `0x40` locked); adds Filipino units (`minuto`, `oras`, `araw`) to `HyphenatedQuantity`; groups `sanhi`/`dahilan` under one `Forbidden` key; expands Filipino contemplated future cues (`isasagawa pa`, `iche-check pa`, `i-test pa`, `nakatakdang suriin`, `susuriin` + enclitics); handles reordered `hindi pa tiyak`/`hindi sigurado` without losing negation preservation; calibrates length bounds to `MaxLength = 1.8`, `LengthSlack = 60`.
- **Practical workflow corpus:** Adds frozen synthetic `tests/ai/practical-workflow-corpus.json` (`36` cases across all 12 strata covering 16 everyday servicing scenarios and paired adversarial mutations) supported by `scripts/evaluate-ai-drafts.py`.

#### Amendment — `bounded-v6` (2026-12-11)

`EditPolicy.BoundedVersion` is bumped from `bounded-v5` to `bounded-v6` (superseding `bounded-v5`; `docs/ai/qualification-record.json` remains inactive; `tests/ai/qualification-corpus.json`, `tests/ai/held-out-corpus.json`, and `tests/ai/practical-workflow-corpus.json` remain unchanged) to add explicit per-model Groq capabilities (including `qwen/qwen3.8-27b` with hidden reasoning), refine the hands-on technician prompt, calibrate English/Filipino/Taglish checker rules, and strengthen offline evaluation:

- **Explicit per-model Groq capabilities & `reasoning_format` binding:** Replaces the `DraftProviderCatalog.ForModel` prefix heuristic with an explicit per-model Groq table (`openai/gpt-oss-120b` and `openai/gpt-oss-20b` use `json_schema`, `AllowedReasoningEfforts = ["low", "medium", "high"]`, default `"low"`, no `reasoning_format`; `qwen/qwen3.8-27b` uses `json_object` because live Groq probing showed `json_schema` triggers `400 json_validate_failed` corruption on Qwen sampling while our local parser enforces exact `{status, suggestion}`, `AllowedReasoningEfforts = ["none", "low", "medium", "high"]`, default `"none"`, and sends `reasoning_format: "hidden"` only when `reasoning_effort != "none"`; unlisted Groq models get `json_object`, no reasoning parameters, and refuse any explicitly configured `Ai:ReasoningEffort` with `503 ai_configuration`). `DraftProvider.Resolve` resolves model capabilities before validating `Ai:ReasoningEffort`. `OllamaDraftService` rejects any leaked `<think>`/`</think>` markers inside `suggestion` (`leaked_reasoning`). `QualificationBinding.OptionsNode` and `scripts/qualification_binding.py` bind `reasoning_format` (`null` when not sent) in `options_sha256`.
- **Hands-on technician `bounded-v6` prompt:** Updates `EditPolicy.Bounded` to everyday small-team computer-servicing technician documentation style in ordinary EN/FIL/Taglish, explicitly preserving common English IT terminology (`RAM`, `SSD`, `HDD`, `PSU`, `driver`, `Windows`, `printer`, `Wi-Fi`, `LAN`, `restart`, `reformat`, `test`, `backup`, `black screen`), forbidding generic AI intro/outro filler and ITSM/ITIL jargon, preserving incompleteness and leading speaker/entry labels plus `[redacted]`, and performing any reasoning internally before emitting strict JSON.
- **Checker calibration:** Canonicalizes Filipino `itim [na|ang] screen` -> `black [na|ang] screen` (preserving Filipino function words and negation checks so retaining natural `black screen` in Filipino notes does not trip `novelty`/`dropped_content`), and matches English `not been tested` / `not ... yet` consistently with `not tested` / `not yet` while keeping all safety guards (`NeutralEditorial` zero-overlap, locked scalars/digits/units/IDs, `OutputScreen`, `Forbidden`, `Antonyms`, `Status`, `Uncertainty`, `Modality`, `Roles`) intact.
- **Frozen `held-out-v2-corpus.json` & evaluator validity:** Adds independent 24-case frozen `tests/ai/held-out-v2-corpus.json` (`12 strata × 2` with paired adversarial mutations), adds `superficial_change` (catching unit-spacing, framing-header newline/strip, and capitalization-only edits) and `generic_filler` detectors in `scripts/evaluate-ai-drafts.py` so neither earns `eligible_for_usefulness_review` credit, and applies audited proposition-only equivalence normalization (`na-check`, `hindi pa nagawa/tapos`, `na-approve`, `hindi pa sigurado/tiyak`, `black screen`, framing-header newline folding) without weakening scalar, negation, or forbidden-assertion screening.

#### Amendment — `bounded-v7` (2026-12-12)

`EditPolicy.BoundedVersion` is bumped from `bounded-v6` to `bounded-v7` (superseding `bounded-v6`; `docs/ai/qualification-record.json` remains inactive; all frozen corpora remain unchanged) to close runtime semantic action/state gaps diagnosed from `bounded-v6` qualification screening (including Filipino `walang binurang file` -> `Walang binuong file.`):

- **Targeted `bounded-v7` prompt hardening:** Preserves the everyday small-team computer-servicing EN/FIL/Taglish tone and anti-filler/anti-ITIL rules while explicitly protecting Filipino and Taglish action verbs, object relationships, negation, uncertainty, temporal status, and completion state across critical distinctions (delete vs create including `binura`/`nabura` vs `binuo`/`nabuo`, modify vs preserve, backup vs restore vs recovery, attempted vs completed replacement, pending vs completed work, suspected fault vs confirmed root cause, reported observation vs verified finding, pending approval vs approved action, workaround vs permanent repair, boot/power-on vs complete verification, not reproduced vs repaired, and not checked vs no fault found), instructing the model to keep original critical verbs/clauses when uncertain.
- **Independent runtime semantic action/state guard (`BoundedLexicon.ActionStates`, `BoundedFacts`, `BoundedFidelity`):** Adds deterministic, morphology/affix-aware runtime preservation checks (`action_state`) independent of offline `scripts/evaluate-ai-drafts.py` across those critical distinctions in EN/FIL/Taglish (handling Filipino verbal infixes/prefixes/linkers such as `binura`/`binurang`/`nabura`/`nagbura`/`na-delete` vs `binuo`/`binuong`/`nabuo`/`bumuo`/`na-create`, `binago`/`nabago` vs `ligtas`/`intact`/`preserved` without false-tripping homographs `buong`, `bago`, `bagong`, or `pagbabalik`), extends `Uncertainty`, `Attribution`, `Status`, `Forbidden`, and `NotNegated` for Filipino/Taglish suspected/reported/verified/confirmed/approved/repaired/completed forms, preserves empty `FindNeutralEditorialSafetyOverlaps()`, and re-pins the checker fingerprint and shared Python/C# qualification binding vectors.

### Qualification as a separate activation

Selecting a provider and model does not qualify them. Qualification is a separate activation recorded in `docs/ai/qualification-record.json`. That file does not exist yet and is inactive until a real evidence packet and an owner acceptance exist. The record binds:

provider; exact model id; model version evidence; system-prompt SHA-256; inference options hash; corpus version and hash; safety-policy version; evidence report hash; reviewers as recorded; owner acceptance reference.

Groq exposes no immutable weight digest. The version evidence is therefore recorded as the literal `unavailable`; a digest is never invented. Any mismatch between the running configuration and the record means unqualified. The capability field `qualified` is true only with a matching active record. Binding rules and the canonical-JSON hash are in `docs/ai/qualification.md`.

## Consequences

- Synthetic text is processed by a third party. Only synthetic text may be sent.
- The `bounded` policy accepts useful rewrites that the strict guard rejects, at the cost of weaker deterministic assurance and heavier reliance on human review.
- Capability and provenance responses gain `qualified` semantics and `editPolicy` (SPEC-006).
- Constitution invariant 6 says "self-hosted". A separate, droppable proposal amends it; this ADR does not edit the constitution.

## Risks

- Third-party processing of synthetic text. Free-tier terms may allow provider-side training or retention, so real or realistic-looking confidential text must never be used.
- Quota, rate-limit and availability limits; outages return the existing AI 503/504 errors and never block manual work.
- Prompt injection from source text: source is data, never instructions; output is schema-checked and human-reviewed.
- Credential leakage: key in the server secret store only.
- Model drift: the provider can change served weights without a digest change, so the evidence report ages. Re-qualify on any provider or model change.
- Lexicon coverage gaps in the bounded validator.

## Rollback

Set `Ai:Enabled=false` or `Ai:AllowExternalSynthetic=false`, or set `Ai:EditPolicy=punctuation`. Rotate or remove `Ai__groq__ApiKey`. No schema change is involved; ordinary operations are unaffected.
