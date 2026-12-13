# Goldtech Post-Remediation Security & Reliability Audit (2026-12-13)

- **Date:** 2026-12-13
- **Audit Baseline:** `daa581fd3ea3ef92c501603cfcf8d56748479cad` (`docs/security/audit-2026-12-12.md`, merged in PR `#152` -> `9a671406e87fca6602f741e3b1f9ad92119831c5`)
- **Integrated Protected `main` SHA:** `fdc7dc654ebfcdc19e2a22bbbd732baa202d6746` (serialized protected-main merges of PRs `#153`–`#159` under owner decision `DEC-REM-MERGE-01 = A`, zero `--admin` bypasses)
- **Disposition Totals (Honest Evidence Accounting):**
  - **Findings fixed & verified integrated on `main` (`VERIFIED_INTEGRATED`):** **44 / 44** (`F-01`–`F-44`)
  - **Findings independently reviewed by `AG-SECURITY-REVIEW`:** **36 / 44** (PRs `#153`–`#158`); remaining **8 / 44** (PR `#159`) underwent structured main-agent security review, full 15/15 cross-platform GitHub Actions CI (Windows desktop, Flutter, Web), and owner merge authorization (`DEC-REM-MERGE-01 = A`) due to subagent quota exhaustion
  - **Findings deployed & verified live in staging (`VERIFIED_STAGING`):** **0 / 44** — durable staging migration/deployment, Netlify republish, and versioned client package rebuilds are explicitly deferred to a separate authorized release session per owner decision `DEC-REM-DEPLOY-02 = B` (live staging remains untouched on `daa581f` with `Ai__Enabled=false`)
  - **Findings refuted / false positive:** **0**
  - **Findings explicitly risk-accepted by owner:** **0** (owner scope/signing decisions `D-01=B`, `D-02=A`, `D-03=A` implemented)
  - **Findings blocked:** **0**
  - **Newly discovered regressions left unresolved:** **0** (all issues raised during independent reviews of `#153`, `#154`, `#155`, `#156`, and `#158` were fixed and re-verified prior to merge)

---

## 1. Before-and-After Verification Matrix

| Verification Suite | Baseline (`daa581f` / `9a67140`) | Integrated Candidate (`main` `fdc7dc6`) | Evidence |
|---|---|---|---|
| Backend PostgreSQL 18 Integration (`Goldtech.Api.Tests`) | 895 passed | **918 passed, 0 failed, 0 warnings** | `verify.py --scope api` (PG 18) + GitHub CI |
| Desktop Core Unit Tests (`Goldtech.Desktop.Core.Tests`) | 1028 passed | **1033 passed, 0 failed, 0 warnings** | `dotnet test -c Release --filter "Kind!=Integration"` + Windows CI |
| Desktop/API PG 18 Integration (`verify-desktop-integration.py`) | 48 passed | **48 passed, 0 failed** | `verify-desktop-integration.py` (exact inventory) + CI |
| Web Unit & Workflow Tests (`apps/web`) | 62 passed | **67 passed, 0 failed** | Vitest + `tsc --noEmit && vite build` (`npm ci --ignore-scripts`) + CI |
| Mobile Widget & Unit Tests (`apps/mobile`) | 64 passed | **68 passed, 0 failed** | `flutter analyze --fatal-infos` (0 issues) + `flutter test` + CI |
| Landing Build & Resilience Tests (`apps/landing`) | 11 passed | **25 passed, 0 failed** | Vitest + `tsc --noEmit && vite build` (0 `localhost:5173` in `dist/`) + CI |
| Cloud Release Operator, Recovery & DB Privilege Tests (`infra/cloud/tests`) | 87 passed | **130 passed, 0 failed** | Stateful Render simulator, real PG 18 ACL/marker/canary, real GPG |
| AI Qualification & Evaluator Tests (`tests/ai`) | 45 passed | **45 passed, 0 failed** | `unittest discover -s tests/ai` + CI |
| Staging Compose & Caddy Policy (`tests/staging`) | 4 passed | **6 passed, 0 failed** | `test_compose.py` + Caddy 2.11.9 `validate`/`adapt` + CI |
| Backend Contract Fixtures (`tests/backend-contract`) | 4 passed | **4 passed, 0 failed** | 45 OpenAPI paths, 33 runtime exchanges + CI |
| CI Evidence Guard Tests (`tests/ci`) | 5 passed | **5 passed, 0 failed** | Exact inventory & preflight safety checks + CI |
| Disposable Docker PG 18.7 Migration & Encrypted Backup Rehearsal | Legacy | **PASS** (all 9 migrations, encrypted restore, full 21-table ACL matrix) | `rehearse-migration.sh` (`postgres:18.7@sha256:64c8b0d...`) |
| Secret Scan (`gitleaks`) | 0 real leaks (14 historical fixture FPs) | **0 leaks** (`9a67140..fdc7dc6` + full working tree) | `gitleaks git --redact` + `gitleaks dir --redact` |
| Dependency & Container Scans (`trivy fs`, `trivy image`, `npm audit`, NuGet) | Unscanned final image | **0 CRITICAL / 0 HIGH** across all lockfiles and final Render Ubuntu 24.04 image (`sha256:35b98d1...`) | `trivy fs`, `trivy image`, `npm audit`, `dotnet list --vulnerable` |

---

## 2. Targeted Security & Reliability Re-Audit Findings

1. **Release Operator Safety (`F-01`, `F-07`–`F-13`, `F-31`, `F-32`, `F-35`, `F-40`, `F-42` — PRs `#155`, `#156`, `#157`):**
   - Verified two-stage barrier cutover: `goldtech_runtime` stays `NOLOGIN` until the candidate image digest is verified live under `closed` maintenance (`GET /health/ready` returns `200 {"status":"maintenance_bootstrap"}` without DB access), eliminating the old-image resume window (`F-01`).
   - Verified post-cutover recovery uses unique `recovery-attempt-<id>` phases with fresh bounded TTLs (`F-07`), fail-closed CLI authenticated HTTP canary & target-bound forward-fix (`F-08`), single-owner drift-safe Render env reconciliation (`F-09`), full runtime/AI/container reviewed-source diff (`F-10`), fail-closed `seed_target` and 21-table effective privilege matrix (`F-11`), strict recovery-key path separation with ephemeral `0700` GPG homedir & `--no-symkey-cache` (`F-12`), fresh transition revalidation & explicit `faulted`/`containment_failed` ledger states (`F-13`), named migration container cleanup (`F-31`), libpq keepalives via `psql -d` (`F-32`), strict unedited approval comment validation (`F-35`), `set +e` rehearsal cleanup (`F-40`), and unexpired `Commands` preservation (`F-42`).

2. **API Ingress, Barrier Ordering, CSP & Input Validation (`F-02`, `F-03`, `F-18`, `F-19`, `F-37`, `F-38`, `F-39` — PRs `#155`, `#154`, `#158`):**
   - Exact `/health/live` and `/health/ready` probes are isolated from unmatched `/health/*` floods (`F-02`).
   - Anonymous, login (single trailing-slash normalized), credentialed (`ActiveSessionRateLimitIndex` bounded at 4096 entries), and per-user rate limits prevent anonymous or fake-Bearer saturation (`F-03`).
   - Pre-auth closed barrier rejects API traffic before `UseAuthentication()`, yielding zero session DB queries during closed maintenance (`F-18`).
   - Full same-origin CSP, `Permissions-Policy`, unconditional `AddServerHeader=false`, 1 MiB body limit, and gated OpenAPI enforced (`F-19`).
   - Asset command replay authorization re-checked in-transaction (`F-37`), embedded NUL bytes rejected with HTTP 400 (`F-38`), `IHostEnvironment` + `RequestAborted` + 8s healthcheck timeout + OpenAPI `ETag`/`503` aligned (`F-39`).

3. **Web & Mobile Session Safety (`F-05`, `F-06`, `F-20`, `F-21`, `F-27` — PR `#153`):**
   - Flutter logout immediately wipes RAM + storage pre-network and writes a durable logout tombstone (`noBackupFilesDir`/`XDG_STATE_HOME`) blocking auto-restore if KeyStore deletion fails (`F-05`).
   - Web logout immediately clears state, aborts in-flight calls, writes a non-secret cross-tab logout-pending marker blocking silent restore, retries once on stale CSRF, and warns truthfully when the `HttpOnly` cookie could not be revoked remotely (`F-06`).
   - Bounded single-flight CSRF fetch with 1x safe retry (`F-20`), strict WHATWG origin + `/api/` URL validation (`F-21`), sanitized mobile errors + superseded-login token revocation + client disposal (`F-27`).

4. **Backend Performance, RMA Recovery & Retention (`F-04`, `F-14`–`F-17`, `F-23` — PRs `#158`, `#159`):**
   - `GET /api/v1/product-service-cases` reduced from **201 sequential queries** to **1 joined `AsNoTracking` `READ ONLY` SELECT** (`132ms` across 105 cases in PG 18 test) (`F-15`).
   - `GET /api/v1/reports/operational-summary` collapses up to 40 Web polling requests into **1 role-scoped SQL aggregate request** (`F-04`, `F-23`).
   - Supervisor RMA `Assessing` handover (`POST .../reassign`) preserves notes and enforces `AssessmentReconfirmationRequired` before completion (`F-14`).
   - Streaming `AsAsyncEnumerable()` AI report narrative bounded at 4000 chars with `IX_Events_TicketId_Action_Id` (`F-16`); `ExpiredRecordCleanupService` with `IX_Sessions_ExpiresAt` and `IX_Commands_ExpiresAt` pauses during maintenance barriers (`F-17`).

5. **Client Workflows, Signing & Supply Chain (`F-22`, `F-24`–`F-26`, `F-28`–`F-30`, `F-33`, `F-34`, `F-36`, `F-41`, `F-43`, `F-44` — PRs `#154`, `#157`, `#158`, `#159`):**
   - Web `ManualIntakeForm` synchronous ref guard prevents duplicate submissions (`F-28`); `TicketTechnicalPanel` is strictly read-only per `D-02=A` (`F-29`).
   - Mobile gates inspection on `Technician` + `currentUserId == asset.technicianId` (`F-24`), awaits QR error dialog with camera pause (`F-25`), and fails closed on default Android `release` builds per `D-03=A` (`F-26`).
   - Desktop Core enforces atomic `SessionSnapshot`, approved `PortalLinks` origins, session-scoped cancellable RMA writes with deterministic CTS disposal, and fail-closed repeated-cursor rejection (`F-44`).
   - Supply chain pins `postgres:18.7@sha256:64c8b0d...` everywhere, adds `--ignore-scripts`, removes Landing `localhost:5173` fallback (`F-22`), hardens Caddy CSP/cache/XFF (`F-41`), and adds Landing `ErrorBoundary` + guarded storage + manifest validation + HSTS (`F-43`).

---

## 3. Documented Residual Risks & Next-Session Release Prerequisites

- **Staging Deployment Deferred (`DEC-REM-DEPLOY-02 = B`):** Before deploying `main` (`fdc7dc6` + PR `#160`) to durable staging, run the hardened `populated_release.py` preflight, disposable Neon branch rehearsal, exact-SHA Issue `#43` owner commitment comment, two-stage `closed` -> `canary` -> `release` cutover (keeping `Ai__Enabled=false`), bounded live staging acceptance, and versioned Windows x64 ZIP + Android arm64 APK rebuilds (`-PgoldtechAllowTestSigning=true`, truthful `test-signed`) to new immutable R2 paths + updated Netlify `releases.json`.
- **Free-Tier Render Public Ingress (`F-02`, `F-03`):** Without a paid edge WAF, Render Free cannot provide per-client L3/L4 isolation or trusted multi-hop IP verification; layered anonymous/login/authenticated partitioning protects authenticated capacity within application limits.
- **Offline Remote Revocation (`F-05`, `F-06`):** Local logout is fail-closed across tabs and restarts, but offline devices cannot reach `/api/v1/auth/logout` (nor delete browser `HttpOnly` cookies in JS); remote tokens remain valid server-side until expiry or network revocation.
- **GitHub Approval Identity (`F-35`):** Structured unedited Issue `#43` approval comments bind target, SHA, and image, but a GitHub username alone cannot cryptographically separate human vs automation using the same account.
- **Academic Android Signing (`F-26`, `D-03=A`):** Default `release` builds now fail closed; academic staging APKs built with `-PgoldtechAllowTestSigning=true` remain truthfully labeled `"signatureStatus": "test-signed"` (in-place upgrade from a debug-signed APK requires matching certificate or clean reinstall).
- **Native Windows Interactive UI (`F-44`):** Automated Windows compilation, 1033 desktop unit tests, and automated Windows smoke passed in GitHub Actions; interactive Windows 11 GUI acceptance remains outside headless Linux/CI execution.
- **Render Free Idle Sleep (`F-17`):** Periodic retention sweeps pause while Render Free idles to zero; startup catchup runs automatically on boot.
- **AI Remains Disabled in Staging (`F-16`, `F-30`):** `Ai__Enabled=false` remains unchanged; AI activation is explicitly out of scope for this remediation sprint.
