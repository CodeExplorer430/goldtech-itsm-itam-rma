# Documentation assistance qualification

No model is currently qualified for the documentation pilot, local or hosted. No provider or model is assumed free or accepted. The historical Qwen3.5 2B measurements show narrow punctuation preservation and latency only. They do not demonstrate useful ticket refinement, work-log refinement or technical/RMA narrative drafting. The backend now requires an explicit `Ai:Model` configuration; absent or blank configuration fails with the existing `ai_configuration` 503 error before network I/O. Configuration is an operator selection, not a model acceptance decision. Manual record operations remain independent.

## Reproducible evaluation

Run `python3 -m unittest discover -s tests/ai -v` and `python3 scripts/evaluate-ai-drafts.py --reference-baseline`. The reference baseline is engineering-authored synthetic text, not model output. It must never be used as model acceptance evidence. The corpus contains 60 unique language/context inputs derived from 15 underlying scenarios applied to four contexts. This reuse is explicit; it is not 60 independent operational observations. Filipino/Taglish annotations require independent language review before release use.

The seven test groups exercise all 60 positive references, 180 separate adversarial mutations (identifier loss, invented outcome and required proposition deletion), unchanged/punctuation-only output, missing/unknown cases and deterministic report formatting. Screening checks exact protected scalars, required authored propositions and prohibited conclusions. It accepts meaningful reordered reference prose that the production strict token guard intentionally rejects. This distinction exposes the missing useful-refinement capability instead of loosening the runtime guard to make results green.

For independently collected candidate text, provide a JSON object mapping every case ID to output text and run `python3 scripts/evaluate-ai-drafts.py --outputs candidate.json --model-digest DIGEST`. The report records corpus hash and model provenance, coverage, screening safety, passthrough and eligibility for usefulness review, separately for all twelve language/context strata. Human usefulness scores remain unassessed until independent review. It always returns qualification=UNQUALIFIED. A successful process exit means the bounded screening checks passed, not that the model passed semantic or product acceptance. No LLM judge or detached token score certifies truthfulness.

## Required independent review

For every candidate output, reviewers must assess each annotated fact, the actor/object relationship, completed versus pending work, negation, uncertainty, quantities/units, identifiers and dates. Record unsupported or omitted claims, and whether the result materially improves readability while retaining the original language. No-op, punctuation-only and safe refusal outputs receive no useful-refinement credit. Readability must be assessed independently of factual safety. Human assessment and model/runtime/prompt/options hashes belong in the acceptance packet; do not fabricate reviewer identities or business approval.

Before expanding expensive inference, screen a bounded representative subset across all languages and tasks. Run the full corpus only when screening demonstrates useful changes without critical factual violations. Retain separate cold/warm latency, truncation, schema/timeout/unavailability and sampled memory measurements. Existing 30-second timeout, bounded request/response sizes and ordinary-operation failure isolation remain intact. The 128-token output bound is a known limitation for longer contexts; test truncation explicitly before any future reviewed limit change.

## Proposed human qualification protocol

This is a proposed engineering gate, not an approved business requirement or automatic model certification. Before a model can be considered for a human acceptance decision, reviewers must find zero critical factual violations across the complete evaluated set and useful refinement on at least 80% of cases in every language/context stratum. With the present five-case strata, that means at least four useful outputs out of five in each of the twelve strata. Aggregate averages cannot conceal a weak language or task. Passthrough, punctuation-only output and refusal receive zero usefulness credit. The evaluator intentionally does not invent human scores or enforce this subjective gate as an automated truth claim.

Freeze the model digest, runtime, prompt/options and corpus before qualification. Have an eligible human reviewer assess factual faithfulness and a second human reviewer assess usefulness; record their actual identities, case decisions and disagreements. Unresolved disagreements block acceptance. In addition to the public engineering corpus, obtain independently authored held-out cases with new underlying fact scenarios covering every language/context. Review those outputs without treating the published reference wording as the only valid answer. Record the held-out inventory, results and limitations in the acceptance packet; insufficient held-out evidence blocks model qualification. No source archives or confidential operational records may be used without separate authorization.

Passing the proposed gate only makes the evidence eligible for the separately recorded human security/product acceptance decision. It does not authorize production deployment, schema/authentication changes, wider runtime rewriting or automatic draft acceptance. Until that decision is recorded, model status remains UNQUALIFIED and ordinary manual operations remain available.

## Proposed deterministic template

`render_report` in the evaluator is a plain-text, versioned non-AI formatting baseline. It renders exactly supplied case/model/serial/received/status fields and recorded narrative; external signature and approval fields remain blank. It rejects missing or extra authoritative fields. This template is not connected to the user-facing report API and is not an approved Goldtech form. Existing API report JSON and client workflows remain unchanged.

No migration, new role or endpoint shape is introduced. Resource authorization, source-version checks, original preservation, explicit human acceptance and write-free generation remain required. Wider semantic rewriting requires a revised safety specification and human security review, not a relaxed test oracle.

## Qualification record and binding (ADR-0008)

Qualification is a separate activation, recorded in `docs/ai/qualification-record.json`. The committed file is an inactive placeholder. It stays inactive until a real evidence packet and an owner acceptance exist, and it must not be filled from reference baselines, mocks or judge output.

The record binds these fields: provider; exact model id; model version evidence; system-prompt SHA-256; inference options hash; corpus version and hash; safety-policy version; evidence report hash; reviewers as recorded; owner acceptance reference. The model version evidence is the runtime digest where one exists (Ollama). Groq exposes no immutable weight digest, so for `groq` it is the literal `unavailable`; a digest is never invented, and provider-side weight changes are a known residual risk.

The binding hash is the SHA-256 over the UTF-8 canonical JSON of the binding fields: object keys sorted, no insignificant whitespace. The server recomputes it from the running configuration (provider, model id, prompt, options) plus the record's corpus, policy, report and acceptance fields. If any bound value differs, the configuration is unqualified, the capability `qualified` is false, and provenance reports `unqualified`. A matching active record is the only way `qualified` becomes true. `scripts/qualification_binding.py` and the C# binding assert the same test vector, including control characters and a non-BMP character.

The record also depends on the edit policy: evidence gathered under `punctuation` does not qualify `bounded`, and the safety-policy version in the record names the policy it covers.

## Binding rules, residual risks and the checker fingerprint

These rules are enforced by `src/Goldtech.Api/Ai/QualificationBinding.cs` and mirrored for hashing by `scripts/qualification_binding.py`. Qualification is true only when every one holds: status `accepted`; schema 1; provider and model id equal the running ones (case-sensitive); the record's prompt and options hashes equal the live ones; the safety-policy version equals the live edit policy's; `corpus_version` and `corpus_sha256` equal the constants compiled into the API (`QualificationCorpusVersion`, `QualificationCorpusSha256`, kept equal to `tests/ai/qualification-corpus.json` by a test); the evidence report hash is 64-hex; at least two distinct reviewers cover `factual_review` and `usefulness_review`, each with a valid ISO date from 2026-01-01 and not in the future; the owner acceptance is a link to an issue or pull request comment or review in this repository; and the binding hash equals its recomputation. A reviewer name is compared after Unicode NFKC, removal of format and zero-width characters, whitespace collapsing, trimming and case-insensitive comparison.

Model version evidence: for a local runtime it must be the 64-hex digest the runtime reports and must equal the operator's `Ai:ModelVersion` (case-sensitive). For an external provider it must be the literal `unavailable`; a hosted provider cannot truthfully claim a weight digest, and a digest is never invented.

Where the record is read: `qualification-record.json` beside the API binaries (copied from `docs/ai/qualification-record.json`; an image build must also copy that file into its build context or the image stays unqualified). `Ai:QualificationRecordPath` is a test seam honoured only when the host environment is Development or Testing; Staging and Production ignore it.

### The checker is part of the qualified behaviour

The record binds `safety_policy_version`, but a version string alone cannot notice that the checker changed. `AiQualificationBindingTests.CheckerSourceIsPinnedToItsSafetyPolicyVersions` hashes `BoundedFidelity.cs`, `BoundedFacts.cs`, `BoundedLexicon.cs`, `OutputScreen.cs`, `DocumentDrafts.cs` (the strict guard, `punctuation-v1`) and `EditPolicy.cs` (line endings normalised to LF) and compares them with a pinned fingerprint and the pinned version strings. Rule: any change to those files, including lexicons and thresholds, requires bumping `EditPolicy.BoundedVersion` and/or `PunctuationVersion` for the policy affected, re-pinning the test, and re-qualifying; an existing record then fails with `safety_policy_mismatch`. Do not re-pin the fingerprint without the bump.

### Honest residuals

- The binding hash is unkeyed. It detects drift between a record and the running configuration; it does not prove the record is authentic. Anyone who can change the repository can write a self-consistent record. The control is human pull-request review of the record plus the owner acceptance comment it links. A required-review rule (for example CODEOWNERS on `docs/ai/qualification-record.json`) is recommended but does not exist yet.
- Not bound by the hashes: Ollama `num_ctx`, `num_gpu`, `num_thread` and `think`; the local runtime endpoint; the few-shot example turns used by `punctuation`; the JSON wrapping of the user message; request timeouts, retries and the circuit breaker; provider-side weight changes behind the same hosted model id.
- The parsed record is cached once per process. Revoking a qualification, or fixing a record, needs a restart. A transient read error on first use is cached too and also needs a restart; the failure mode is always unqualified, never qualified.
- The deterministic checker is a heuristic, and qualification never replaces the mandatory human review of each draft.

## What is not human acceptance

An LLM judge, a reference baseline, unit-test mocks, the screening evaluator, a passing CI run and a successful fidelity check are not human acceptance. Factual-faithfulness and usefulness decisions come from independent human reviewers, and the acceptance decision is the owner's, recorded separately. Do not fabricate reviewer identities or approvals.
