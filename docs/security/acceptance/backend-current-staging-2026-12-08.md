# Current backend security/schema decision packet — updated 2026-12-09

**Purpose:** evidence for human review of the synthetic staging candidate. This is not approval or a production-readiness statement. It supersedes the older baseline description in [backend-2026-12-08.md](backend-2026-12-08.md) for current source status; that file remains a historical evidence snapshot.

## Exact source under review

| Source | Exact SHA | Scope |
| --- | --- | --- |
| Protected `main` | `ba6abd9ea8b9f4a670720752a8acbda83f2eea54` | Current merged backend baseline |
| PR #77 | `a12a8102545c5a4d383659774436baaf363ca629` | Requester visibility, OpenAPI and regression tests |
| PR #78 | `c1d7d19ca5b44a95e89e948c2e90cb09a10c4458` | Render single-origin image, ingress validation and Free-tier Blueprint correction |
| PR #76 gate implementation | `69870d6bd880586112678677c933cb6263bbe29a` | Target-bound deployment evidence guard; the PR's packet update is documentation-only |
| Local composed index tree | `a1b1150bdfa09d4401a769f8251d0825cea3fc16` | Exact three PR heads composed over current `main` for integration tests |

The three PRs remain drafts and are unmerged. At this packet update, PR #77's required checks pass on its listed head. PR #78's Blueprint-only correction at `c1d7d19` is undergoing current-head checks; its code image is unchanged from the locally tested candidate. PR #76 passed required checks on its prior documentation head `3d3c9a6`; this packet revision requires another current-head check before integration. The separately composed backend tree passed the PostgreSQL API suite: 152 passed, 0 failed, 0 skipped. No human review is recorded on PRs #76–#78.

Frozen OpenAPI v1 for PR #77: 38 paths; `docs/api/openapi-v1.json` SHA-256 `60b974c8467a86ef374513cf1c444265ba25e5f761e8f59d1fc84f4957281b03`. Generated runtime fixtures SHA-256 `85391e10e205068684b85c68217b1e84a27448e499b77bcd1fd21ccbe0dabe44`.

Exact-main artifact run [48097250363](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48097250363) completed successfully for source/coordinator SHA `ba6abd9ea8b9f4a670720752a8acbda83f2eea54` after all required main checks passed. Artifact manifests bind output hashes, workflow inputs, test evidence and provenance to that SHA. Both packages are private GitHub workflow artifacts, retained for three days; neither is a public release.

| Artifact | ID | SHA-256 | Platform/signature | Test evidence |
| --- | --- | --- | --- | --- |
| [Windows x64 ZIP](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48097250363) | `16183409119` | `18574458fa1d7ff5e9b3a74d5cd04eb41ff2f317d00f85e6112fbec334df7001` | Windows 11 24H2 x64 minimum; self-contained .NET 10.0.15; **unsigned** | 662 desktop unit tests, 0 failed/skipped; automated Windows smoke 61 passed, 11 informational |
| [Android arm64 APK](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/48097250363) | `16185930146` | `cc90af9b100adab52d37b86fda921ea5068d3677d061d53fac3a8e5eaf9d6a79` | Android 7 / API 24 minimum; **test-signed** v2 with Android debug certificate | 20 mobile tests, 0 failed/skipped; Flutter 3.47.5 |

I downloaded the artifacts and verified each SHA-256 against the manifest and `SHA256SUMS`; the Windows ZIP passed archive integrity. These packages were built from current merged main, so they do not contain PR #67's unmerged client changes. Automated smoke is not interactive Windows UI acceptance; the APK was not installed on a physical device.

## Security and schema evidence

- **Identity and sessions:** opaque CSPRNG session tokens are stored as SHA-256 hashes, expire after eight hours, recheck account enablement/security stamp and are revoked on logout. Browser sessions use Secure, HttpOnly, SameSite=Strict cookies, exact-origin checks and CSRF tokens. Native clients use bearer sessions. Evidence is in `src/Goldtech.Api/Identity/` and `tests/Goldtech.Api.Tests/RetryAndSessionTests.cs`, including expiry, logout revocation and failed-login revocation.
- **Resource authorization:** tickets are requester-scoped; technician details are staff-only. PR #77 filters requester history and normal/idempotent responses to intake, status and resolution, and prevents requester access to diagnoses, findings, work logs and technical draft context. `tests/Goldtech.Api.Tests/TicketTests.cs`, `DiagnosisTests.cs` and `DraftOriginTests.cs` cover the disclosure and role boundaries. Technician diagnosis verification is required before resolution.
- **Mutation safety:** retry keys are actor/operation scoped; changed-payload reuse conflicts. Concurrent duplicate creates and stale ETag updates have single-winner tests. Asset replacement, ticket transitions and audit persistence use database transactions. Relevant tests include `RetryAndSessionTests.cs`, `TicketTests.cs`, `AssetTechnicalTests.cs` and `ProductServiceReplayTests.cs`.
- **Database/audit:** the six existing EF migrations are additive in this candidate; PRs #76–#78 add no schema migration. The runtime role is non-owner and cannot perform DDL or mutate immutable audit rows. On the disposable Neon branch, direct and pooled TLS connections passed hostname verification and channel binding; runtime DDL and audit UPDATE/DELETE/TRUNCATE were denied. Six migrations plus replay produced 25 tables, 73 indexes, 40 foreign keys and eight audit triggers. A PostgreSQL dump restored into an isolated database and migration history matched.
- **Sensitive data and AI:** synthetic records only. No credentials or real Goldtech records enter prompts or repository fixtures. Hosted AI remains disabled because included Hugging Face capacity/permission is unverified. Paper signatures, warranty decisions and external purchasing approvals remain out of scope.
- **Deployment boundary:** local image `sha256:a12aeacb8dedb643e44e40eed9212a299a8d35c671190b916c1c612d04e57222`, labeled source `c52c3cb78b80ca93472c29c148d9da4c4e00ffb5`, was scanned with Trivy 0.71.0 and the 2026-12-08 13:05 UTC database: 0 critical, 0 high, 58 medium, 5 low, 0 unknown. Report hash is recorded in [PR #78](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/78#issuecomment-7521858993). This local candidate is not a final-main release image.
- **Render Free ingress:** current official docs state web-service inbound IP rules require Scale or Enterprise, and Free web services are public. PR #78 at `c1d7d19` removes its unsupported empty `ipAllowList` setting and warns that the review-only Free Blueprint is publicly reachable. Its placeholder digest and all deployment gates remain. The authenticated Render workspace has no Goldtech service; no deployment was attempted. The CLI's remote Blueprint validator timed out during TLS negotiation, so only local YAML parsing and the cloud unit suite are evidenced for that correction.

## Human decision and unresolved risks

- Miguel authorized the synthetic academic staging scope conditionally, subject to review and passing gates. That is not independent authentication/security approval.
- **Human technical approval remains required** for the custom session scheme, browser origin/CSRF behavior, bearer revocation, requester data boundary, release evidence and ingress trust before broad staging exposure. No approval is recorded for the exact heads above.
- The Render account has no Goldtech service, the GitHub repository has no protected staging environment, and Render's app-observed ingress peer/client-IP behavior is unverified. Do not deploy or enable the placeholder image until these are resolved and target-bound evidence exists.
- Neon durable branch `br-billowing-bar-bi2x7s9z` / database `goldtech_synthetic` was inspected read-only and remains unmigrated. Disposable branch `br-lucky-fire-biou4rtp` held migration and restore tests; no durable seed occurred.
- No provider-backed model qualified, no external inference was sent, and no Windows interactive, physical Android QR, final signed release or public HTTPS acceptance is claimed.

## Requested human review

Review the exact PR heads in the first table, especially PR #77 authorization/schema visibility and PR #78 authentication/forwarded-header boundaries. Record approval or required changes on the relevant PRs. This packet intentionally records no approval on the human reviewer's behalf.
