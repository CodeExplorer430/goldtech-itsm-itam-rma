# Synthetic staging provider experiments

This is an explicit synthetic-only extension to ADR-0004's local pilot, accepted for the synthetic academic pilot by [ADR-0008](../adr/0008-bounded-semantic-ai-editing.md). Hosted adapters do not replace mandatory local inference, and they do not authorize real company records, production use, paid usage or any specific model. All outputs require human review and are unqualified until a matching active qualification record exists; no provider or named model is assumed free or accepted. No remote requests or model qualifications were performed to write this document.

The existing `IAiDocumentDraftService` remains the boundary. `AddDrafting` registers its bounded HTTP client and shared circuit; no Program changes are needed. `Ai:Enabled=false` disables inference before network I/O (503 `ai_disabled`), including Render previews. Existing no-model behavior remains 503 `ai_configuration`.

Operator-only configuration (environment variables use double underscores):

| Setting | Default / behavior |
|---|---|
| `Ai:Provider` | `ollama`; alternatives `local-compatible`, `openrouter`, `huggingface`, `groq` |
| `Ai:Model` | Required explicit model ID; no model selected implicitly |
| `Ai:ModelVersion` | Optional operator-recorded immutable version/digest; absent stays null, never inferred |
| `Ai:EditPolicy` | `punctuation` (default, strict) or `bounded` (ADR-0008); server configuration only |
| `Ai:MaxCompletionTokens` | Default 1024; bounds 128-2048 |
| `Ai:ReasoningEffort` | Model-specific: `openai/gpt-oss-20b` and `openai/gpt-oss-120b` allow `low` (default), `medium`, `high`; `qwen/qwen3.8-27b` allows `none` (default), `low`, `medium`, `high` and automatically sends `reasoning_format: "hidden"` when effort != `none`; models without reasoning support refuse any explicitly set `Ai:ReasoningEffort` with 503 `ai_configuration` |
| `Ai:OllamaUrl` | `http://127.0.0.1:11434`; loopback origins or exact `http://ollama:11434` |
| `Ai:LocalUrl` | `http://localhost:8080`; loopback origins or exact `http://inference:8080` |
| `Ai:AllowExternalSynthetic` | Absent/false; must equal `true` for remote inference |
| `Ai:SyntheticDataOnly` | Absent/false; operator must attest an isolated synthetic deployment before setting `true` |
| `ASPNETCORE_ENVIRONMENT` | Must be exactly `Staging` for remote inference |
| `Ai:openrouter:ApiKey` / `Ai:huggingface:ApiKey` / `Ai:groq:ApiKey` (`Ai__groq__ApiKey`) | Server secret store only; required for selected remote provider |

Local origins reject userinfo, paths, queries, fragments and arbitrary network hosts. Compose service names are fixed allowlists, not permission to trust any private network. Runtime DNS/network policy must keep these names inside the isolated inference network. The gateway must never route to inference ports. HTTP redirects, ambient HTTP proxy settings and cookies are disabled in the registered transport.

Remote endpoints are fixed in code: [OpenRouter chat completions](https://openrouter.ai/docs/api/api-reference/chat/send-chat-completion-request) [Hugging Face chat completion](https://huggingface.co/docs/inference-providers/tasks/chat-completion) and Groq (`https://api.groq.com/openai/v1/chat/completions`, OpenAI-compatible). They use compatible non-streaming structured JSON requests. The local-compatible adapter supports a configured llama.cpp/vLLM-compatible endpoint; compatibility depends on installed runtime/model and is not a claim of live testing. Unsupported structured-output options fail visibly instead of silently changing provider or stripping safeguards.

Groq model candidates (none pre-approved, none qualified): `openai/gpt-oss-20b` and `openai/gpt-oss-120b` (`json_schema`, `reasoning_effort` in `low|medium|high`, default `low`, no `reasoning_format`), or `qwen/qwen3.8-27b` (`json_object` with strict local `{status, suggestion}` validation because `json_schema` triggers Groq `400 json_validate_failed` corruption on Qwen sampling; `reasoning_effort` in `none|low|medium|high`, default `none`, sending `reasoning_format: "hidden"` only when `reasoning_effort != "none"`). Unlisted Groq models use `json_object` with no reasoning parameters and fail closed (`503 ai_configuration`) if `Ai:ReasoningEffort` is set. Groq exposes no immutable weight digest, so `Ai:ModelVersion` evidence is the literal `unavailable` and a digest is never invented. Free-tier terms may allow provider-side training or retention: send synthetic text only.

The synthetic flags are a deployment assertion, not a PII detector. Do not enable them on a deployment that can ingest confidential data. No automatic local-to-remote fallback exists. API input/context authorization, conservative fidelity checking and ordinary-save boundaries remain intact.

A generation has one 30-second budget including up to two exponential-backoff retries for 429/5xx (200/400 ms unless bounded Retry-After applies). Retry-After above two seconds fails unavailable instead of violating the server's delay. Retries can incur duplicate provider charges; no paid inference is authorized by these configurations. Caller cancellation propagates, output is capped at 32 KiB / 6,000 characters, inputs at 4,000 characters. Three failed generations open a shared 30-second circuit; success resets it. Existing endpoint capacity admits one generation at a time. Error responses contain normalized codes, not provider error bodies, keys or source text.

Successful and fidelity-rejected responses include additive `provenance`: provider, external/local indicator, requested model, optional configured version, generation UTC time, elapsed milliseconds, `editPolicy`, `qualification` (`unqualified` unless a matching active record exists) and `reviewStatus=required`. Early refusal has null provenance because no generation happened. This adds OpenAPI types; regenerate the composed running API contract during serial integration. No database migration is introduced.

Local providers refuse model names ending in `-cloud` or `:cloud` (503 `ai_configuration`), because a signed-in daemon forwards them to its vendor. The check is by name: also disable cloud models on the runtime itself.

Selecting a remote provider also changes the client contract: `GET /api/v1/ai/capabilities` reports `external: true`, and every draft request needs `externalProcessingConsent: true` or gets 403 `ai_consent_required` before any provider call (SPEC-006). Clients that do not send the field stop getting suggestions from a remote provider; manual editing is unaffected. Consent adds a condition and never replaces the flags above.

Qualification is governed by `docs/ai/qualification.md` and the record `docs/ai/qualification-record.json` (not yet created): synthetic English/Filipino/Taglish screening, measured cold/warm/first-token and total latency, process-tree memory, concurrency and independent factual/usefulness review. Non-streaming adapters cannot claim first-token timing; measure it in a separate direct runtime benchmark. No 4B/9B/12B/20B model should be downloaded/run until capacity permits. Historical failures stay negative evidence. Core manual operations remain usable when inference is unavailable.

## Diagnostics

Each failed provider call writes one `Warning` line (logger `Goldtech.Api.Ai.OllamaDraftService`) with fixed fields only: `provider`, `model`, `outcome` (`ai_unavailable`, `ai_timeout`, `ai_invalid_output`, `ai_circuit_open`), `http_status` (only when the provider answered), `retry_after_s` (only when it sent `Retry-After`), `attempts`, `reason` (invalid output only: `finish_reason_not_stop`, `refusal_or_tool_call`, `extra_fields`, `bad_status`, `leaked_reasoning`, `too_long`, `malformed_json`, `over_32k`) and `exception_type` (the type name only). A suggestion refused by the output check writes one `Information` line (logger `Goldtech.Api.Ai`) with `policy` (`punctuation-v1` or `bounded-v7`) and `reason`: the bounded checker's token (`negation`, `status`, `action_state`, `novelty`, ...), or `punctuation_guard`, `output_screen` (credential or instruction text the source did not contain) or `model_needs_clarification`. The HTTP response is unchanged. Never logged: request or response bodies, headers, the API key, source text, suggestion text, provider error bodies or exception messages. How to read it: `http_status=429` with `retry_after_s` is a rate limit (a wait above two seconds is not retried, so the client sees 503 `ai_unavailable`); `http_status=400` (or 401/404) is a rejected request, meaning an unsupported parameter, a bad key or a wrong model id, is not retried, and counts toward the circuit breaker, so three in a row yield `ai_circuit_open` for 30 seconds; `ai_invalid_output` with a `reason` is a provider answer that was refused as unusable; and an `Information` refusal line is a well-formed answer that the fidelity check declined, which is a safety decision, not a failure.

## Verification evidence (2026-11-08)

- TDD: new provider suite initially produced 11 failures; disabled-provider regression separately failed before the kill switch. Final `dotnet test tests/Goldtech.Api.Tests --no-restore --filter 'FullyQualifiedName~DraftProviderTests|FullyQualifiedName~OllamaAdapterTests|FullyQualifiedName~AiQualificationTests' --verbosity quiet`: 29 passed, zero failed/skipped. Uses injected synthetic HTTP handlers, not live providers.
- `python3 -m unittest discover -s tests/ai -v`: seven passed. `python3 scripts/evaluate-ai-drafts.py --reference-baseline`: 60/60 authored references screen-safe, explicitly UNQUALIFIED; no model inference evidence.
- `python3 scripts/verify.py --scope bootstrap`: PASS. `git diff --check`: PASS. `gitleaks git --staged --no-banner --redact`: no leaks found.
- Database-backed endpoint regression and composed OpenAPI regeneration are serial integration gates; this worktree has no configured disposable test database. No model download, provider credential validation, real inference, production qualification or Windows/UI acceptance was performed.
- `dotnet build src/Goldtech.Api/Goldtech.Api.csproj -c Release --no-restore --verbosity minimal`: succeeded, zero warnings/errors. Scoped `dotnet format whitespace` verification for API AI files and provider tests: both exited zero.
