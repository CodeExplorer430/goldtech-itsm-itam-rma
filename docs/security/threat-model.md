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

## Account Administration & Password Recovery Threat Model (2026-12-14, Issue #163)

| Threat (STRIDE) | Attack Vector | Mitigation & Verification |
|---|---|---|
| **Elevation of Privilege** | `AccountAdmin` grants `AccountAdmin` to self or accomplice, or modifies protected operator accounts | Role allowlist restricts HTTP role writes to `{Requester, Technician, Supervisor, AssetAdmin, ServiceStaff}`; self-targeting & `IsProtected`/existing-`AccountAdmin` targets return `403`; PostgreSQL trigger `trg_guard_account_admin_membership` independently blocks `goldtech_runtime` from mutating `AccountAdmin` rows in `AspNetUserRoles`. |
| **Elevation of Privilege** | Stolen unattended `AccountAdmin` browser session creates accounts or issues password resets | Recent reauthentication (`POST /api/v1/auth/reauthenticate`, 15-minute window on `Session.ReauthenticatedAt`) required for all sensitive administrative mutations (`403 reauthentication_required`). |
| **Information Disclosure** | Public account enumeration on `/reset-password` or `/activate` | Constant-format generic `400 invalid_or_expired_credential` for missing, expired, wrong-purpose, consumed, wrong-user, disabled, or expired accounts; strict rate limiting on unauthenticated redemption endpoints. |
| **Information Disclosure** | One-time activation/reset credential leaked via logs, `Commands` idempotency cache, browser history, or URLs | Credentials returned once with `Cache-Control: no-store`, never stored in `Commands` or `SecurityEvents`, stored in DB only as SHA-256 hash (`AccountCredentials`), never placed in URL query strings; native clients link only to canonical base pages. |
| **Tampering / Replay / Race** | Concurrent reset redemption, login vs reset/disablement, or activation code redeemed on reset endpoint | Atomic transaction consumes `AccountCredentials` (`ConsumedAt IS NULL AND RevokedAt IS NULL AND Purpose = @expected`), verifies `TargetSecurityStamp`, updates Identity password + `SecurityStamp`, deletes all `Sessions`, evicts `ActiveSessionRateLimitIndex`, and revokes superseded credentials. |
| **Spoofing / Stale Restoration** | Database backup restore reactivates previously unused recovery credentials or old sessions | Post-restore operator procedure revokes all `AccountCredentials` and `Sessions` and rotates `SecurityStamp` where required; bounded retention purges expired/consumed/revoked credentials while preserving append-only `SecurityEvents`. |
| **Information Disclosure** | `AccountAdmin` inspects private employee ticket/RMA narratives during offboarding | `/api/v1/accounts/{id}/responsibilities` returns aggregate counts only; `AccountAdmin` holds zero domain ticket/asset/RMA read privileges by itself. |
| **Repudiation** | Admin actions attributed to target employee or audit rows altered/deleted | `SecurityEvents` records authenticated admin as `ActorId` and affected user as `TargetUserId`, enforced append-only by both PostgreSQL triggers and EF `SaveChangesAsync` plus `SELECT, INSERT`-only DB grants. |

Threat model is incomplete until actual identities, network deployment and data categories are confirmed. Do not assert PCI, GDPR or another compliance framework automatically applies.
