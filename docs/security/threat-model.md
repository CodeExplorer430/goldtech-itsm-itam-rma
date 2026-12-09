# Preliminary threat model (STRIDE-oriented)

| Trust boundary | Threat | Control / test |
|---|---|---|
| Browser/WPF/mobile ↔ API | Auth bypass / object ID enumeration | Resource-scoped policies, explicit 403/404 tests, no direct DB credentials |
| API ↔ PostgreSQL | Inconsistent repair/component moves | Transactions, constraints, optimistic concurrency, idempotency on retryable commands |
| API ↔ file storage | Malware, path traversal, cross-user access | MIME/content/type/size checks, generated names, private storage, scanned uploads, signed authorized downloads |
| API ↔ Ollama | Prompt injection, PII leak, model outage | Isolated endpoint, minimized context, no tools/writes, bounded input/timeout, nonblocking fallback |
| API ↔ hosted provider (`groq`, ADR-0008; synthetic Staging only) | API-key leakage; prompt injection from source text; data egress of non-synthetic text; SSRF or redirect abuse; provider outage, quota or terms change; unqualified or drifted model | Key only in server secret store (`Ai__groq__ApiKey`), never logged or returned; source treated as data, schema-checked output, no tools/writes, human review; disabled by default and gated by `Ai:AllowExternalSynthetic`, `Ai:SyntheticDataOnly`, Staging and per-request consent; fixed endpoint in code, no redirects/proxy/cookies; bounded timeout, retries and circuit, normalized errors, no automatic fallback, manual work unaffected; qualification binding makes any model/prompt/options change unqualified |
| Reports ↔ users | Leakage/falsified approvals | Authorized data filters, paper signature placeholders only, audit, watermark draft if not final |
| CI ↔ dependencies | Token misuse or compromised package | least privileges, SHA-pinned actions after review, reviewed locks and dependency scans |
| Logs / backups | Secrets/PII exposure or unrecoverable state | redaction, retention, encrypted backup, restore testing, appropriate operator controls |

Threat model is incomplete until actual identities, network deployment and data categories are confirmed. Do not assert PCI, GDPR or another compliance framework automatically applies.
