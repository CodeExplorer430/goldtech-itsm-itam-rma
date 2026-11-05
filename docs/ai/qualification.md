# Documentation assistance qualification

No model is currently qualified for the mandatory documentation pilot. The historical Qwen3.5 2B measurements show narrow punctuation preservation and latency only. They do not demonstrate useful ticket refinement, work-log refinement or technical/RMA narrative drafting. The backend now requires an explicit `Ai:Model` configuration; absent or blank configuration fails with the existing `ai_configuration` 503 error before network I/O. Configuration is an operator selection, not a model acceptance decision. Manual record operations remain independent.

## Reproducible evaluation

Run `python3 -m unittest discover -s tests/ai -v` and `python3 scripts/evaluate-ai-drafts.py --reference-baseline`. The reference baseline is engineering-authored synthetic text, not model output. It must never be used as model acceptance evidence. The corpus contains 60 unique language/context inputs derived from 15 underlying scenarios applied to four contexts. This reuse is explicit; it is not 60 independent clinical or operational observations. Filipino/Taglish annotations require independent language review before release use.

The seven test groups exercise all 60 positive references, 180 separate adversarial mutations (identifier loss, invented outcome and required proposition deletion), unchanged/punctuation-only output, missing/unknown cases and deterministic report formatting. Screening checks exact protected scalars, required authored propositions and prohibited conclusions. It accepts meaningful reordered reference prose that the production strict token guard intentionally rejects. This distinction exposes the missing useful-refinement capability instead of loosening the runtime guard to make results green.

For independently collected candidate text, provide a JSON object mapping every case ID to output text and run `python3 scripts/evaluate-ai-drafts.py --outputs candidate.json --model-digest DIGEST`. The report records corpus hash and model provenance, coverage, screening safety, passthrough and eligibility for usefulness review, separately for all twelve language/context strata. Human usefulness scores remain unassessed until independent review. It always returns qualification=UNQUALIFIED. A successful process exit means the bounded screening checks passed, not that the model passed semantic or product acceptance. No LLM judge or detached token score certifies truthfulness.

## Required independent review

For every candidate output, reviewers must assess each annotated fact, the actor/object relationship, completed versus pending work, negation, uncertainty, quantities/units, identifiers and dates. Record unsupported or omitted claims, and whether the result materially improves readability while retaining the original language. No-op, punctuation-only and safe refusal outputs receive no useful-refinement credit. Readability must be assessed independently of factual safety. Human assessment and model/runtime/prompt/options hashes belong in the acceptance packet; do not fabricate reviewer identities or business approval.

Before expanding expensive inference, screen a bounded representative subset across all languages and tasks. Run the full corpus only when screening demonstrates useful changes without critical factual violations. Retain separate cold/warm latency, truncation, schema/timeout/unavailability and sampled memory measurements. Existing 30-second timeout, bounded request/response sizes and ordinary-operation failure isolation remain intact. The 128-token output bound is a known limitation for longer contexts; test truncation explicitly before any future reviewed limit change.

## Proposed deterministic template

`render_report` in the evaluator is a plain-text, versioned non-AI formatting baseline. It renders exactly supplied case/model/serial/received/status fields and recorded narrative; external signature and approval fields remain blank. It rejects missing or extra authoritative fields. This template is not connected to the user-facing report API and is not an approved Goldtech form. Existing API report JSON and client workflows remain unchanged.

No migration, new role or endpoint shape is introduced. Resource authorization, source-version checks, original preservation, explicit human acceptance and write-free generation remain required. Wider semantic rewriting requires a revised safety specification and human security review, not a relaxed test oracle.
