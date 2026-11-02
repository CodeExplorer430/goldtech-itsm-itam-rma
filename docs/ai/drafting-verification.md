# AI drafting verification — 2026-11-02

Scope: ticket-context read-only drafting backend. Spec006, generated OpenAPI and synthetic examples are published in this branch. RMA report context and human-acceptance provenance for NEW unsaved drafts require separate integrations; no claim of full client acceptance or complete milestoneE.

- Locked restore/Release build:0warnings/errors; PostgreSQL/API+unit tests55passed0failed0skipped. Includes model-output fidelity, signed quantities, English/Filipino/Taglish source, unrelated-record denial before inference, stale source version, no generation writes, persisted report source instead of caller inventions, credential-marker refusal before inference, injection-like input, malformed structured output, timeouts, unavailable inference and continued manual ticket creation.
- Formatting verification and diff-check pass. Dependency audit reports no vulnerable packages. Pinned Gitleaks8.30.0 scan of indexed source: no leaks.
- Conservative fidelity checking permits only narrow transformations. It does not prove truthfulness; suggestions always require user review. Source/output bodies are not logged. Test adapters are injected only by test hosts, not a publicly selectable production mode.
- No schema migration and no client-owned edits in this endpoint PR. New-record accepted/original provenance belongs in a separately reviewed ordinary-save change; the generation endpoint must remain write-free.

## Hardware/model experiment

Installed Ollama0.13.5 rejected qwen3.5:4b pull withHTTP412 (newer runtime required). Downloaded official Ollama0.40.13 LinuxAMD64 archive into ignored task-local storage, verified its published SHA256, and started it on loopback11439 with cloud disabled, integrated GPU off, one request/model, context2048. No global binary replacement or production service was performed.

Qwen3.5:4b official registry model downloaded, digest d8b0f5e9760cd1682034f292d7ef72ec46f432149be0df7574bf2d6e92e38c04; size3324173934bytes;4.2B Q4_K_M. Model metadata exposes Apache licensing; upstream license source https://huggingface.co/Qwen/Qwen3.5-4B. This is artifact/license evidence, not legal approval for deployment.

Benchmark uses synthetic source strings, CPU-only Ryzen5 3500U,2inference threads,2048context,64output tokens,temperature0 on a shared development host. Requests are direct to the local model API, not end-to-end authenticated API throughput tests. API drafting timeout remains30seconds and is intentionally not raised merely to mask poor inference performance.

| Request | Wall latency | Model load | Output tokens | Under30s API budget |
|---|---:|---:|---:|---|
| en | 63.081s | 22.266s | 29 | False |
| fil | 41.365s | 0.006s | 34 | False |
| taglish | 35.164s | 0.002s | 31 | False |

Peak RSS of the owned Ollama process tree sampled every100ms: 38281216bytes (36.5MiB). This is sampled process RSS, not guaranteed system peak or VRAM. All3 replies changed content words (added tense, conjugation, or translation); conservative validation would reject them. Qwen3.5:4b on this constrained shared CPU configuration does not meet the30second API budget and is **not selected as a usable pilot model**. Core operations remain available, and AI failure is explicitly surfaced. Benchmarking a smaller model or better isolated hardware remains follow-up work.
