# AI drafting verification — 2026-11-02

Scope: ticket-context read-only drafting backend. Spec006, generated OpenAPI and synthetic examples are published in this branch. RMA report context and human-acceptance provenance for NEW unsaved drafts require separate integrations; no claim of full client acceptance or complete milestoneE.

- Locked restore/Release build:0warnings/errors; PostgreSQL/API+unit tests68passed0failed0skipped (latest local verification on 2026-11-03). Includes model-output fidelity, signed quantities, English/Filipino/Taglish source, unrelated-record denial before inference, stale source version, no generation writes, persisted report source instead of caller inventions, credential-marker refusal before inference, injection-like input, malformed structured output, timeouts, unavailable inference and continued manual ticket creation.
- Formatting verification and diff-check pass. Dependency audit reports no vulnerable packages. Pinned Gitleaks8.30.0 scan of indexed source: no leaks.
- Conservative fidelity checking permits only narrow transformations. It does not prove truthfulness; suggestions always require user review. Source/output bodies are not logged. Test adapters are injected only by test hosts, not a publicly selectable production mode.
- No schema migration and no client-owned edits in this endpoint PR. New-record accepted/original provenance belongs in a separately reviewed ordinary-save change; the generation endpoint must remain write-free.

## Known limits of the bounded checker

`BoundedFidelity` (policy `bounded-v7`, ADR-0008) is deterministic and fails closed, but it compares exact protected scalars and small English/Filipino word lists. A pass is never evidence that the rewrite means the same thing; every suggestion still needs human review and the checker is not a truthfulness or diagnosis certificate.

What it compares (multisets unless noted): identifiers and numbers (including `[redacted]` and order for identifiers and dates; an uppercase acronym matching the exact alpha prefix of a hyphenated identifier already in source, e.g. `RAM` from `RAM-08`, is tolerated without letting the identifier drop; `2x4 GB` / `2 x 4 GB` multiplication forms normalize without creating an `x4` token), quantity-unit pairs and bare unit words (Mbps is not Gbps, `ms` is not `m`, including Filipino hyphenated `minuto`/`oras`/`araw`), signed numbers, comparison and sign symbols with their adjacent number (ordered), number words and ordinals, dates and times, directional words (from/to/by/with/via) before an identifier or number, negation (English as one class with contractions expanded plus `not been tested` / `not ... yet` alignment; `hindi`/`di`/`'di`/`wala`/`walang` as the Filipino negative-outcome class `fil-neg`, `ayaw` as a separate class, enclitics tolerated between `hindi` and `sigurado`/`pa`, and reordered `hindi pa tiyak`/`hindi sigurado` normalized without losing negation), uncertainty and qualifiers (including Filipino `hinihinala`/`hinala` and `reported`/`iniulat`/`sabi ng`/`ayon sa`-style attribution preservation when present in the source, honoring `task`/`recordKind` for persisted report and RMA context), modality/future/condition cues (including Filipino contemplated future `susubukan pa`/`gagawin pa`/`isasagawa pa`/`iche-check pa`/`i-test pa`/`nakatakdang suriin`/`susuriin` + enclitics), quantifiers, status and outcome words (ignoring immediately negated completion/approval/verification/confirmation verbs in English, Filipino, and Taglish), morphology-aware semantic action/state classes (`action_state`: delete vs create including `binura`/`nabura` vs `binuo`/`nabuo`, modify vs preserve, backup vs restore vs recovery, attempted vs completed replacement, workaround vs permanent repair, boot vs complete verification, not reproduced vs repaired, and not checked vs no fault found), actor role words (ordered), and mid-sentence capitalised names (excluding sentence starts and starts after `(`, `-`, `–`, never `,`). Filipino `itim [na|ang] screen` canonicalizes to `black [na|ang] screen` (preserving Filipino function words and negation checks) so retaining natural `black screen` in Filipino notes does not falsely trip `novelty`/`dropped_content`. Forbidden words (approvals, outcomes, recommendations including imperative `replace`, diagnoses, confirmed/verified claims in EN/FIL/Taglish, causes such as "due to", and grouped `sanhi`/`dahilan`) may not appear more often than in the source. Antonym pairs may not be introduced. A narrow, audited plain workplace `NeutralEditorial` vocabulary (zero ITSM/ITIL/SLA/CMDB jargon and zero overlap with safety lexicons including `ActionStates`) is excluded only from novelty counting while still counted in `dropped_content`. Server framing headers (`Ticket report source:`, `Customer-product report source:`, and Filipino equivalents) are stripped when omitted by the draft. Output with invisible, direction-changing or private-use characters the source lacked is refused, and Unicode minus, dash and fullwidth signs are folded to ASCII first.

Thresholds (constants in `BoundedFidelity`): output length 0.5 to 1.8 times the source plus a flat 60 characters, at most 6000 characters; new content words at most 35% of the output's non-neutral content words and at most 3 plus 10% of the source's content words (distinct); at most 35% of the source's content words missing; language shift (share of Filipino function words) at most 0.5. They were set against the synthetic corpus references, not against model output, and need re-measuring with real model output during qualification.

Inherent limits, not covered and not to be presented as covered:

- Verb and actor binding. "Customer restarted PC-004, technician replaced PSU" and the same sentence with the verbs swapped look identical.
- Negation scope. "Did not reseat cable; cleaned fan" and "Reseated cable; did not clean fan" have the same negation count.
- Who did what to which item when no identifier, unit or cue word marks it; nouns swapped without a cue.
- Causality or diagnosis stated without a listed cue word, including plain Filipino `"kaya"` (like English `"so"`), which is unguarded unless an explicit diagnostic/causal cue (`dahil`, `dahilan`, `sanhi`, `due to`, `because`, etc.) appears; and new facts that stay under the novelty limits.
- Words and phrasings outside the lexicons, including most Taglish constructions.
- Number-to-noun pairing when the number has no unit and the source has fewer than two identifiers or quantities.
- Language shifts when the source has no function words.

The checker refuses some faithful rewrites (false rejects are accepted by design): it keeps `ayaw` and English `neg` apart from `fil-neg`, and refuses a rewrite that reorders identifiers, dates or directional phrases, or adds completion/not-yet cues. Of the 60 synthetic corpus references, 52 pass; the pinned list of the other 8 and the reason for each is in `tests/Goldtech.Api.Tests/AiBoundedFidelityTests.cs`. The `KnownLimit_` tests in `AiBoundedHardeningTests.cs` assert the two limits above that the checker currently lets through.

The checker source is pinned: `AiQualificationBindingTests.CheckerSourceIsPinnedToItsSafetyPolicyVersions` fails when any checker, lexicon, threshold, strict-guard, edit-policy, or `ProductService/RmaNarrativeContextReader.cs` file changes without the `bounded-v7` / `punctuation-v1` version being bumped and the fingerprint re-pinned. A qualification record binds the version, so a changed checker needs re-qualification (see `docs/ai/qualification.md`).

## Hardware/model experiment

Installed Ollama0.13.5 rejected qwen3.5:4b pull withHTTP412 (newer runtime required). Downloaded official Ollama0.40.13 LinuxAMD64 archive into ignored task-local storage, verified its published SHA256, and started it on loopback11439 with cloud disabled, integrated GPU off, one request/model, context2048. No global binary replacement or production service was performed.

Qwen3.5:4b official registry model downloaded, digest d8b0f5e9760cd1682034f292d7ef72ec46f432149be0df7574bf2d6e92e38c04; size3324173934bytes;4.2B Q4_K_M. Model metadata exposes Apache licensing; upstream license source https://huggingface.co/Qwen/Qwen3.5-4B. This is artifact/license evidence, not legal approval for deployment.

Benchmark uses synthetic source strings, CPU-only Ryzen5 3500U,2inference threads,2048context,64output tokens,temperature0 on a shared development host. Requests are direct to the local model API, not end-to-end authenticated API throughput tests. API drafting timeout remains30seconds and is intentionally not raised merely to mask poor inference performance.

| Request | Wall latency | Model load | Output tokens | Under30s API budget |
|---|---:|---:|---:|---|
| en | 63.081s | 22.266s | 29 | False |
| fil | 41.365s | 0.006s | 34 | False |
| taglish | 35.164s | 0.002s | 31 | False |

Memory measurement correction: the original 100ms sampler captured only the Ollama main process (36.5MiB), because the runner was spawned from another Go thread. That number is NOT valid model/whole-process-tree peak RSS. A post-benchmark process snapshot recorded runner RSS3707624KiB and main RSS21800KiB, totaling3729424KiB (3642.0MiB); model API reported size3077528615bytes and size_vram0. These are a point-in-time RSS snapshot and runtime-reported allocation, not an observed peak. The original raw benchmark JSON is retained locally for traceability; no valid peak-memory claim is made. All3 replies changed content words (added tense, conjugation, or translation); conservative validation would reject them. Qwen3.5:4b on this constrained shared CPU configuration does not meet the30second API budget and is **not selected as a usable pilot model**. Core operations remain available, and AI failure is explicitly surfaced. Benchmarking a smaller model or better isolated hardware remains follow-up work.

## Bounded smaller-model experiment

Official registry qwen3.5:0.8b digest de63045f29755d4721c09d54c9b45c2dadb644f4fd7d604d4cac90d96049971c; size1322069277bytes; 752.39M Q8_0. Same3 synthetic inputs, source language, CPU2threads,2048context,64output limit and prompt as the4b experiment; one loaded model only.

| Request | Wall latency | Model load | Output tokens | Under30s |
|---|---:|---:|---:|---|
| en | 15.761s | 7.158s | 32 | True |
| fil | 9.406s | 0.002s | 46 | True |
| taglish | 5.411s | 0.001s | 27 | True |

Corrected process-tree sampler enumerating all parent thread children observed 1836642304bytes sampled peak RSS (1751.6MiB); approximate100ms sampling, not guaranteed true peak/VRAM. English explicitly requested clarification; Filipino and Taglish replies were garbled/invented and failed the conservative fidelity contract. Thus faster latency alone is insufficient: **0.8b is also not selected as a usable pilot model**. A tested compatible model/prompt combination remains an unresolved pilot acceptance dependency. No unsafe fallback or fake-output mode is enabled.

## Historical 2B punctuation experiment — UNQUALIFIED

The bounded final experiment used official qwen3.5:2b (digest0689d44085e06d165161a8a9a1731344278cfb5aade63a3c3dbdb48ab54b130a,2683396812bytes,Q8_0,1.9B) with an explicit punctuation-only example. Direct synthetic request latencies were26.775seconds cold (10.460seconds load),14.226seconds Filipino and16.651seconds Taglish. All3 outputs preserved source wording exactly. This is safe passthrough evidence, not general writing-quality proof.

Authenticated HTTPS calls through the actual drafting endpoint returned suggested with requiresUserReview=true: English14.339seconds,Filipino16.495seconds,Taglish13.999seconds. A fourth unpunctuated Taglish input gained only comma/final punctuation in20.285seconds. All4 outputs passed the fidelity guard. No authoritative records or statuses were written by generation. These are small-fixture results on a shared CPU, not throughput or production latency guarantees. At the time of this experiment the adapter defaulted to the 2B model with 128 output tokens, two CPU threads and context 2048. That implicit model default has now been removed. These punctuation-only samples do not qualify the model for documentation assistance. Explicit operator model configuration and separate factual/usefulness assessment are required. The guard now rejects any added/dropped word, including function words, and changes to case-sensitive units, comparison signs, numeric commas or uncertainty marks, including moving those symbols to another fact; human review remains mandatory and token matching is not a semantic truth certificate. The30second timeout remains unchanged.

Original4B and0.8B failures above remain valid negative evidence. No valid2B peak memory measurement was completed; do not reuse the4B snapshot or0.8B sampler result for it. License metadata and exact downloaded digest were recorded locally; deployment still requires operator review.

## Scope note (2026-12-09)

Everything above is historical local-model evidence under the `punctuation` policy. It does not cover the `bounded` policy or any hosted provider (ADR-0008); no hosted request has been made and no model is qualified. New evidence for those must be recorded separately under `docs/ai/qualification.md`.
