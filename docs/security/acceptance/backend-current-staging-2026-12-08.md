# Current backend security and staging decision packet — updated 2026-12-09

**Purpose:** exact-source evidence for synthetic academic staging review. This packet is not production-readiness certification. It supersedes the older baseline description in [backend-2026-12-08.md](backend-2026-12-08.md), which remains a historical snapshot.

## Exact source and decisions

| Item | SHA / status | Evidence |
| --- | --- | --- |
| Protected `main` | `847b04c296c7372723e7669d4b71e6e4bfa4b6f5` | Current merged source |
| PR #77 ticket privacy | Merged at `847b04c` from `a12a8102545c5a4d383659774436baaf363ca629` | Human synthetic-staging approval recorded on [issue #43](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/issues/43#issuecomment-7523206551) |
| PR #76 Render fail-closed gate | Draft; its branch includes merged main `847b04c` | Removed the self-asserted JSON checker; Render deployment remains disabled; current-head CI is rerunning |
| PR #78 Render single-origin staging | Draft, head `f376ce210ad4b4a9d1918a16e423cbf88415c529` | Current-head/merge-tree and executed client checks passed; proxy/ingress review remains open |
| PR #81 synthetic seed | Draft, head `99167fece9e36b939a8d5dde03cdfaccd3d529d3` | Current-head/merge-tree and executed client checks passed; durable Neon untouched |

The PR #77 approval is limited to requester-safe ticket fields and histories for synthetic academic staging. It is not approval of the authentication scheme, public ingress, production use, or external AI.

## Current main verification

All required main-push workflows completed successfully on `847b04c`:

- [Backend compilation and PostgreSQL integration](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48104222735)
- [Event-tree client verification](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48104222531)
- [Synthetic staging configuration](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48104222865)
- [Backend supplemental evidence](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48104222420)
- [Bootstrap integrity](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48104222535)

Required checks are `repository`, `api`, and `windows`; CI also executed PostgreSQL API integration, desktop unit/integration checks, WPF compile/smoke, React/Vitest, and Flutter analyzer/widget checks. Candidate-composition aggregate jobs are skipped by design. This does not prove physical Android or interactive WPF acceptance.

## Frozen API and current-source artifacts

The merged OpenAPI v1 contains 38 paths. SHA-256: `60b974c8467a86ef374513cf1c444265ba25e5f761e8f59d1fc84f4957281b03`. Generated runtime fixture SHA-256: `85391e10e205068684b85c68217b1e84a27448e499b77bcd1fd21ccbe0dabe44`.

Exact-main artifact workflow [48105037634](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48105037634) succeeded after verifying the requested source SHA and required main push checks. Artifacts are private GitHub downloads retained for three days, not public releases:

| Artifact | ID | Payload SHA-256 | Platform and signing | Test evidence |
| --- | --- | --- | --- | --- |
| Windows x64 ZIP | `16188801268` | `31762d16a7d830099942f98ed982a0329ff0f5013362cd1e58bd0b9726b4c529` | Windows 11 24H2 x64 minimum; self-contained .NET 10.0.15; **unsigned** | 662 unit tests pass, 0 failed/skipped; 61 automated smoke checks pass, 11 informational |
| Android arm64 APK | `16188309236` | `24d50f3935d56ff79d7790b28f39c6480ec2a0653b65c06dcf3000ea519aad53` | Android 7 / API 24 minimum; v2 **test-signed** with debug certificate | 20 mobile tests pass, 0 failed/skipped; Flutter 3.47.5, Java 17.0.21.1 |

I downloaded both artifacts, checked each `SHA256SUMS`, and verified Windows ZIP integrity. Their provenance manifests bind client source, backend/OpenAPI source, lockfile hashes, test evidence and workflow run to `847b04c`. Neither is a production-signed package. No interactive Windows or physical Android acceptance is claimed.

## Security, data and model evidence

- **Identity/session behavior:** opaque CSPRNG tokens are stored hashed, expire after eight hours, recheck account enablement/security stamp and revoke on logout. Browser uses Secure/HttpOnly/SameSite=Strict cookies, exact-origin validation and CSRF; native clients use bearer sessions. Relevant source is `src/Goldtech.Api/Identity/`; expiry, logout and failed-login cases are in `tests/Goldtech.Api.Tests/RetryAndSessionTests.cs`.
- **Ticket resource privacy:** requester list/detail/receipts redact findings and diagnosis IDs; requester history filters internal events before pagination; draft origins are limited to the requester's own intake; diagnosis reads return 403 on a visible requester-owned ticket and 404 outside scope. Assigned technicians/supervisors retain technical reads. Regressions are covered in `TicketTests.cs`, `DiagnosisTests.cs`, and `DraftOriginTests.cs`. Resolution still requires a current-cycle verified technician diagnosis.
- **Retry, concurrency and audit:** retry keys are actor/operation scoped; payload changes conflict; stale ETags have one-winner tests. Ticket, component and RMA writes persist audit state transactionally. Additive EF history and immutable audit triggers were exercised on disposable PostgreSQL/Neon validation branches; non-owner runtime DDL and audit UPDATE/DELETE/TRUNCATE were denied. No durable Neon migration or seed occurred.
- **Synthetic seed:** local PostgreSQL 18.4 accepted an idempotent API seed with 36 fictional users, 85 internal assets, 120 tickets and 24 external product-service cases. A rerun preserved counts and command/event totals; server tags and QR tokens remained unique. Data is local only.
- **Sensitive content and AI:** no real company records or credentials entered prompts or fixtures. Hugging Face returned no included capacity and `$0` prepaid balance; no hosted request was sent and no model is qualified. AI stays disabled. Signatures, warranty decisions and purchasing approvals remain external.
- **Host guard:** current source rejects a non-configured Host with 421 before routing. The isolated Caddy 2.11.9 test returned 421 for `untrusted.invalid` and reached the upstream path for configured `goldtech.test`. A shared local container with unknown source label returned 400; it was not altered or treated as provenance evidence.
- **Migration release evidence:** an independent review reproduced a false success from fabricated matching proof/target JSON (exit 0). PR #76 removes that CLI command and regression test now rejects it; Render remains denied by `validate_target_binding`. The new migration workflow emits disposable rehearsal evidence. Durable Neon migration and Render verification remain pending.

## Unresolved release gates

- Miguel's PR #77 decision is recorded, but broader human technical approval for the opaque session scheme, browser CSRF/origin boundary, bearer revocation and proxy/client-IP trust is still required before broad staging exposure.
- Render Free web ingress is public and does not provide inbound IP allowlisting. PR #78's candidate has no Goldtech Render service or protected staging environment behind it. No service was created and no public deployment was attempted.
- Neon durable branch `br-billowing-bar-bi2x7s9z` / database `goldtech_synthetic` remains read-only and unmigrated. Disposable migration/restore evidence is not authority to seed the durable branch.
- No provider-backed model qualified. Android device/optical QR and interactive Windows UI tests are still outstanding. The artifacts above are unsigned/test-signed academic test packages only.

## Review request

Review the remaining exact infrastructure/authentication boundary on PR #78 and the migration-target evidence gate on PR #76. PR #77's requester-privacy decision is recorded and merged; no approval is inferred for other gates.
