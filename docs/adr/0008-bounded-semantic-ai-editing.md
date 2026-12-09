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
