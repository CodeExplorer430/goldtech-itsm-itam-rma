# Goldtech Post-Remediation Security & Reliability Audit (2026-12-13)

- **Date:** 2026-12-13 (final post-cutover closure updated 2026-12-14)
- **Audit Baseline:** `daa581fd3ea3ef92c501603cfcf8d56748479cad` (`docs/security/audit-2026-12-12.md`, merged in PR `#152` -> `9a671406e87fca6602f741e3b1f9ad92119831c5`)
- **Released Staging `main` SHA:** `6ca92c7496e987b3df5623ae79209b59669ced78` (PRs `#153`–`#161` merged cleanly without `--admin` bypasses; 5/5 `main` push workflows PASS)
- **Live Staging Candidate Digest:** `ghcr.io/codeexplorer430/goldtech-staging@sha256:e4551e757bad0d723d0960acfcb26b245394b36839b36c6cb3ec850360c692f8` (`linux/amd64`, Trivy 0.71.0: `0 CRITICAL / 0 HIGH / 0 Secrets`, 53 MEDIUM Ubuntu 24.04 base OS, 5 LOW)
- **Authorized Cutover Evidence (`rel-6ca92c7`):**
  - Owner authorization: unedited Issue `#43` comment `7687390428` (`release_commitment=59ef28af0a5c02aa15de6a46f0cee40ff1bea825d6fd5e0da3c6ab6cf76cac38`, `source_sha=6ca92c7496e987b3df5623ae79209b59669ced78`, `reviewed_head=9961c03644dba56296cf2b3a6ca2cfc503f3b71f`).
  - Pre-cutover AI containment applied under owner authorization: `Ai__Enabled=false`, `Ai__AllowExternalSynthetic=false`, `Ai__SyntheticDataOnly=false`, Groq API key removed.
  - Pre-migration encrypted backup (`pre-migration-backup.dump.gpg`, `archive_sha256=8518f96881875383172be2156af9a9e832f157b0c412325af2631b5ff4412307`) captured with separated `0600` recovery key outside the ledger directory and verified restored into isolated PostgreSQL 18 (`restore_verified=true`, `roles_restored=true`, `ownership_and_acls_restored=true`).
  - Migration `20261213000000_RmaHandoverAndRetentionIndexes` applied cleanly under the database write barrier (9/9 migrations, `preserved=true`, 21-table runtime ACL matrix verified).
  - Live two-stage `closed` -> `canary` -> `release` cutover completed via reviewed `compatible-image` recovery attempt `r2-8c665607` (`closed_deploy_id=dep-dcfpfqd6e07s73dk2s7g`, `canary_deploy_id=dep-dcfpi3om7kps73f6sdt0`, `release_deploy_id=dep-dcfpqf6tlv9c73edhkk0`) with authenticated HTTP canary probe + canary preservation + open-edge readiness and strict F-19 CSP verification.
- **Disposition Totals (Honest Evidence Accounting):**
  - **Findings verified live in staging / live cutover (`VERIFIED_STAGING`):** **31 / 44** (12 operator controls exercised live during `rel-6ca92c7` + 19 API/DB/Web findings deployed and verified live on `https://goldtech-service-portal.onrender.com` and live Neon)
  - **Findings verified integrated on `main` (`VERIFIED_INTEGRATED`):** **13 / 44** (5 Android APK findings built/published to R2 `v1.2.0-staging` pending physical Android device acceptance, 1 WPF package finding built/published to R2 `v1.2.0-staging` pending native Windows 11 interactive GUI acceptance, 5 local-staging/CI/supply-chain controls verified in isolated environments, and 2 Landing findings ready for post-merge Netlify deploy from `main`)
  - **Findings independently reviewed by separate read-only security subagents (`AG-SECURITY-REVIEW` / `AG-FINAL-SECURITY`):** **44 / 44**
  - **Findings refuted / false positive / risk-accepted / blocked:** **0** (owner scope/signing decisions `D-01=B`, `D-02=A`, `D-03=A` implemented)
- **Newly Discovered Defects & Real-World Operator Hardening:**
  - *Resolved in PR `#161` (`6ca92c7`):* `ExecutiveSummary.tsx` internal timeout abort handling, `RmaAssessmentViewModel.cs` unmodified reconfirmation save deadlock, `infra/cloud` circular imports, real Neon PG 18 `pg_try_advisory_lock()::text` `'true'`/`'t'` parsing, OpenSSL 3.5+ strict `tls_context()` ECDHE configuration, `AssetLookup.cs` repeated-cursor guard, `operational-summary.ts` 1h `Retry-After` cap, `TicketDetail.tsx` stale `draftOrigins` reset.
  - *Resolved in Closure PR `#162` (uncovered during live `rel-6ca92c7` cutover):*
    1. `infra/cloud/populated_canary.py`: live `Goldtech.Api` `/api/v1/auth/me` returns `{"id", "roles"}` (no `username`/`email`); added DB-resolved `AspNetUsers."Id"` verification with regression tests.
    2. `infra/cloud/populated_barrier.py`: `_prior_barrier_window` now grants a fresh bounded recovery window when `fresh_recovery_window=True` after an expired `engaged`/`canary`/`faulted` barrier.
    3. `infra/cloud/populated_release.py`: `cmd_recover` now defaults `canary_duration_seconds` to `min(1800, contract['max_duration_seconds'])` rather than 300s, preventing real-cloud multi-stage deploys from outrunning the canary TTL.
    4. `infra/cloud/populated_lock.py` & `populated_barrier.py`: added thread-safe 30s background keepalive heartbeats on `AdvisoryLockGuard` so Neon/NAT never silently drops a healthy held advisory lock during multi-minute Render deploys while still failing closed immediately on genuine lock loss.

---

## 1. Before-and-After Verification Matrix

| Verification Suite | Baseline (`daa581f` / `9a67140`) | Released Candidate (`6ca92c7` + Closure PR `#162`) | Evidence |
|---|---|---|---|
| Backend PostgreSQL 18 Integration (`Goldtech.Api.Tests`) | 895 passed | **918 passed, 0 failed, 0 warnings** | `verify.py --scope api` (PG 18) + GitHub CI (`dotnet.yml`) |
| Desktop Core Unit Tests (`Goldtech.Desktop.Core.Tests`) | 1028 passed | **1033 passed, 0 failed, 0 warnings** | `dotnet test -c Release --filter "Kind!=Integration"` + Windows CI |
| Desktop/API PG 18 Integration (`verify-desktop-integration.py`) | 48 passed | **48 passed, 0 failed** | `verify-desktop-integration.py` (exact inventory) + CI |
| Web Unit & Workflow Tests (`apps/web`) | 62 passed | **67 passed, 0 failed** | Vitest + `tsc --noEmit && vite build` (`npm ci --ignore-scripts`) + CI |
| Mobile Widget & Unit Tests (`apps/mobile`) | 64 passed | **68 passed, 0 failed** | `flutter analyze --fatal-infos` (0 issues) + `flutter test` + CI |
| Landing Build & Resilience Tests (`apps/landing`) | 11 passed | **25 passed, 0 failed** | Vitest + `tsc --noEmit && vite build` (0 `localhost:5173` in `dist/`) + CI |
| Cloud Release Operator, Recovery & DB Privilege Tests (`infra/cloud/tests`) | 87 passed | **133 passed, 0 failed** (incl. PR `#162` UUID canary, expired recovery, & heartbeat lock tests) | Stateful Render simulator, real PG 18 ACL/marker/canary, real GPG, real managed Neon rehearsal (`15/15`), real disposable Render verification, and live durable staging cutover (`rel-6ca92c7`) |
| AI Qualification & Evaluator Tests (`tests/ai`) | 45 passed | **45 passed, 0 failed** | `unittest discover -s tests/ai` + CI (`Ai__Enabled=false` in staging) |
| Staging Compose & Caddy Policy (`tests/staging`) | 4 passed | **6 passed, 0 failed** | `test_compose.py` + Caddy 2.11.9 `validate`/`adapt` + CI |
| Backend Contract Fixtures (`tests/backend-contract`) | 4 passed | **4 passed, 0 failed** | 45 OpenAPI paths, 33 runtime exchanges + CI |
| CI Evidence Guard Tests (`tests/ci`) | 5 passed | **5 passed, 0 failed** | Exact inventory & preflight safety checks + CI |
| Live Staging HTTPS & Headless Chrome Acceptance (`https://goldtech-service-portal.onrender.com`) | Pre-remediation `daa581f` | **PASS** (5/5 roles `operational-summary` scopes, `health/live`, `health/ready`, hidden OpenAPI `404`, strict F-19 CSP + `Permissions-Policy` + HSTS, cookie+CSRF `400`/`204`/`401`, NUL byte `400`, AI `404`, headless Chrome 0 CSP violations) | Bounded live acceptance on `dep-dcfpqf6tlv9c73edhkk0` (`6ca92c7`) |
| Versioned Client Packages on Cloudflare R2 (`v1.2.0-staging`) | `v1.1.1-staging` (`b3ea5f1`) | **Published & SHA-256 Verified** (Windows ZIP `66,206,613` B unsigned; Android APK `35,280,499` B `test-signed`; `v1.1.1-staging` preserved untouched) | Public HTTPS download + exact SHA-256 match |
| Secret & Container Scans (`gitleaks`, Trivy 0.71.0, `npm audit`, NuGet) | Unscanned final image | **0 leaks; 0 CRITICAL / 0 HIGH / 0 Secrets** on exact published digest `sha256:e4551e75...` | `gitleaks`, `image-scan.json`, `dependency-scan.json` |

---

## 2. Targeted Security & Reliability Re-Audit Summary

1. **Release Operator Safety (`F-01`, `F-07`–`F-13`, `F-31`, `F-32`, `F-35`, `F-40`, `F-42`):**
   - Proven live during `rel-6ca92c7`: `goldtech_runtime` stayed `NOLOGIN` through Stage 1 (`dep-dcfpfqd6e07s73dk2s7g`, `200 maintenance_bootstrap` + strict F-19 CSP) until the candidate digest was live, followed by Stage 2 (`dep-dcfpi3om7kps73f6sdt0`) authenticated canary + canary preservation, and Stage 3 (`dep-dcfpqf6tlv9c73edhkk0`) open-edge verification.
   - Real-world recovery after barrier expiry (`r2-8c665607`), GPG backup with separated `0600` recovery key & isolated PG 18 restore, 21-table Neon privilege verification, and 30s advisory-lock keepalive heartbeats all verified in production-equivalent cloud operation.
2. **API Ingress, Barrier Ordering, CSP & Input Validation (`F-02`, `F-03`, `F-18`, `F-19`, `F-37`, `F-38`, `F-39`):**
   - Live staging serves strict same-origin CSP, `Permissions-Policy`, HSTS (`max-age=31536000`), `nosniff`, `no-referrer`, `no-store`, hides `/openapi/v1.json` (`404`), rejects embedded NUL bytes with HTTP `400`, and renders the built Web SPA in headless Chrome with zero CSP violations.
3. **Web & Mobile Session Safety (`F-05`, `F-06`, `F-20`, `F-21`, `F-27`):**
   - Live cookie login, `/api/v1/auth/csrf`, missing-CSRF `400` rejection, CSRF-authorized `204` logout, and post-logout `401` verified on `6ca92c7`. Flutter fail-closed logout tombstone & error sanitization packaged in `v1.2.0-staging` APK.
4. **Backend Performance, RMA Recovery & Retention (`F-04`, `F-14`–`F-17`, `F-23`):**
   - Live `GET /api/v1/reports/operational-summary` verified across all 5 synthetic roles (`Technician`, `Requester`, `Supervisor`, `AssetAdmin`, `ServiceStaff`) returning truthful scopes; live `GET /api/v1/product-service-cases` `200` uses single joined query; `20261213000000_RmaHandoverAndRetentionIndexes` live on Neon with `Ai__Enabled=false`.
5. **Client Workflows, Signing & Supply Chain (`F-22`, `F-24`–`F-26`, `F-28`–`F-30`, `F-33`, `F-34`, `F-36`, `F-41`, `F-43`, `F-44`):**
   - Clean `6ca92c7` Windows x64 portable ZIP (`unsigned`) and Android arm64 evaluation APK (`test-signed`, default release fails closed) published to immutable `releases/v1.2.0-staging/` paths on Cloudflare R2; `releases/v1.1.1-staging/` preserved.

---

## 3. Documented Residual Risks & Genuine Limitations

- **Native Windows 11 Interactive GUI Acceptance (`F-44`, `F-14`):** Automated Windows compilation, 1033 desktop unit tests, 48 PG 18 integration tests, and automated Windows CI smoke passed; interactive Windows 11 100%/125%/150% DPI scaling, Narrator, high-contrast, and live desktop logout testing remain pending a native Windows workstation/VM.
- **Physical Android Device Acceptance (`F-05`, `F-24`, `F-25`, `F-26`, `F-27`):** 68/68 Flutter tests, strict release fail-closed signing, and R2 `v1.2.0-staging` APK publication passed; physical optical QR scanning and on-device cloud inspection remain pending because no ADB device was attached during release (`adb devices` empty). The evaluation APK stays truthfully labeled `"signatureStatus": "test-signed"` (matching the local debug evaluation signing certificate for in-place upgrade continuity).
- **Free-Tier Render Public Ingress (`F-02`, `F-03`):** Without a paid edge WAF, Render Free cannot provide per-client L3/L4 isolation or trusted multi-hop IP verification; layered anonymous/login/authenticated partitioning protects authenticated capacity within application limits, and public DoS load testing was intentionally omitted against public staging.
- **Offline Remote Revocation (`F-05`, `F-06`):** Local logout is fail-closed across tabs and restarts, but offline devices cannot reach `/api/v1/auth/logout` (nor delete browser `HttpOnly` cookies in JS); remote tokens remain valid server-side until expiry or network revocation.
- **GitHub Approval Identity (`F-35`):** Structured unedited Issue `#43` approval comments bind target, SHA, and image, but a GitHub username alone cannot cryptographically separate human vs automation using the same account.
- **Render Free Idle Sleep (`F-17`):** Periodic retention sweeps pause while Render Free idles to zero; startup catchup runs automatically on boot.
- **Historical Local Backup Key (`F-12`):** The `rel-6ca92c7` recovery key is strictly separated outside the ledger directory (`0600`), while an earlier Dec 9 historical local backup directory retains a legacy co-located key pending owner retention/rotation decision.
- **AI Qualification Remains Inactive (`F-16`, `F-30`):** Live staging AI was contained (`Ai__Enabled=false`, Groq key removed) and remains disabled pending separate human qualification and activation authorization.
