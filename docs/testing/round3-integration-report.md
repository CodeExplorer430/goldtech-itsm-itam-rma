# Round 3 integration disposition — 2026-11-06

## Decision and actual merge evidence

PR #1 was merged with a guarded merge commit at **fa27380fa05fa65c98fa3973668ac4ebda01efbc**, on 2026-11-06T02:17:20Z. The user explicitly approved its exact head e7d190eeae9be8f6985e88ab73af4b217eb4f541 for a synthetic academic pilot, including identity, authorization, schema and audit privilege limitations. [Attributed decision](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/1#issuecomment-6675067208). This was not an agent-issued independent human review or APPROVE event. Later sensitive packages remain unapproved.

Live main ruleset26365779 required repository/api/windows checks and resolved threads, with zero mandatory approval reviews; no unresolved threads were returned. Exact-head checks passed. The plugin merge operation failed argument binding; `gh pr merge 1 --repo CodeExplorer430/goldtech-itsm-itam-rma --merge --match-head-commit e7d190eeae9be8f6985e88ab73af4b217eb4f541` succeeded without admin/bypass flags. No rules were changed.

The resulting main was independently verified by [Backend/Windows run42149362398](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/42149362398) and [Bootstrap run42149362326](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/actions/runs/42149362326), both successful at fa27380. API job127668537082 passed all32 PostgreSQL tests, zero failed/skipped, locked restore/format/OpenAPI and dependency audit. Same-origin HTTPS smoke passed login, JSON CSRF, rejected/accepted writes and logout revocation. Windows job127668537489 compiled WPF with zero warnings/errors. Bootstrap included the pinned redacted Gitleaks scan. These are remote executed results, not a fresh local full-suite claim.

## Finding-by-finding disposition

Source/test names below refer to the merged foundation, not the later107-test combined candidate.

| Finding | Source and regression evidence | Disposition / boundary |
|---|---|---|
| Resource authorization and role separation | TicketEndpoints.Visible, CanIntake, TechnicalCommand; ObjectAccessAndAssignmentAreResourceScoped; TechnicianCanRecordManualIntakeWithoutReceivingUnassignedReadAccess | Enforced by server. Receipt grants no unassigned visibility; Supervisor assignment differs from assigned-Technician work. New module roles excluded. |
| Browser origin and CSRF | SessionAuth.MapIdentityEndpoints; Program antiforgery middleware; CookieMutationsRequireAntiforgeryToken; main HTTPS smoke | Exact-origin cookie login, Secure/HttpOnly/Strict cookie and JSON CSRF protocol verified. Actual staging proxy trust/Host handling and interactive browser acceptance remain deployment gates. Earlier review cookie-name/SameSite descriptions are superseded by actual __Host-Goldtech/Strict source. |
| Native session lifecycle | SessionAuth.HandleAuthenticateAsync and login/logout; LoginIssuesOpaqueSessionAndLogoutRevokesIt; ExpiredSessionIsRejectedBeforeAccessingTickets; DisabledAccountCannotUseExistingSession; SecurityStampChangeInvalidatesExistingSession; ConcurrentLogoutCannotFailOrDuplicateSecurityAudit | Opaque random256-bit tokens, stored hashes, eight-hour expiry and current-account checks. Platform-protected client storage remains client responsibility. |
| Lockout/provisioning | Program operator provisioning transaction and Identity configuration; PasswordFailuresLockAccountAndRevokeExistingSession | No public registration. Provisioning checks role creation failures. Human pilot approval does not establish Goldtech production account policy. |
| Idempotency/concurrent mutation | TicketEndpoints transaction/advisory lock/ETag paths; SimultaneousDuplicateCreatesPersistOnlyOneTicketAndAudit; ConcurrentCommandsHaveSingleWinnerAndSingleAudit; IdempotentReplayRechecksCurrentRecordAccess | Atomic retry/state/audit and stale-write rejection covered. Later RMA operation-role replay fix belongs to PR #27, not this foundation. |
| Server diagnosis verification | TechnicalCommand/resolve and GET diagnosis ticket/cycle binding; ResolutionRequiresVerifiedDiagnosisInCurrentWorkCycle; FindingsChangeInvalidatesPriorVerificationWithoutRemovingHistory | Current-cycle verification required; findings/reopen invalidate active verification. Privileged direct SQL can bypass API association checks; FK alone is not composite ownership enforcement. |
| Additive migrations | InitialPilot and VerifiedDiagnosis; InitialPilotRowsSurviveDiagnosisMigrationWithSafeDefaults | Legacy narrative/status/version/audit retained and no invented diagnosis. Destructive Down is not a restore strategy. Disposable backup restoration remains required before staging demonstration. |
| Audit immutability | Database.SaveChangesAsync; PostgreSQL reject_audit_change triggers; DatabaseRejectsAuditMutationEvenThroughDirectSql | UPDATE/DELETE guards verified. Owners/superusers retain TRUNCATE/DDL power. Production non-owner grants and negative SQL evidence remain a deployment gate, not certified here. |
| Dependencies and sensitive data | Locked packages, main dependency audit and pinned Gitleaks; minimized ticket responses and auth no-store response | Current merged dependency audit/secret scan passed. Later request-log privacy fix #34 must accompany combined modules; no production data or infrastructure accessed. |

## CI coverage and unresolved integration

Current main runs bootstrap/secret scan, API compilation/PostgreSQL integration/HTTPS smoke/dependency audit and native Windows WPF compilation. It does not yet run desktop Core unit tests, React or Flutter tests.

[PR #6](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/6), initially inspected head b370c3025034095a39e9660d626879d2e29ff8d4, already supplies separate Windows unit/build/automated-smoke jobs, Linux desktop HTTP/PostgreSQL integration, React TypeScript/Vitest and Flutter analyzer/widget jobs. It uses locked dependencies, pinned actions, .NET global.json, Node26.11.1 and Flutter3.47.5 pinned revision6a19cca56475dbfba1478ee68d7bd0c2ef891da1. Revalidate these against any refreshed client snapshots.

Its recorded frozen composite run41994650585 passed659 Windows unit,48 Linux desktop integration,9web and17Flutter tests, plus automated smoke35PASS/3INFO. This report inspected the existing PR evidence; those suites were not reexecuted locally this round. Ordinary event-tree run41994650424 failed because client source/locks were absent. Preserve that failure: merge client-owned sources only through their owners' reviewed PRs, refresh CI's base after PR #1, and validate actual head/merge/main. No Windows PostgreSQL or interactive UI acceptance is claimed. No duplicate CI implementation is introduced.

## Contracts and next packages

Published foundation contract: docs/api/openapi-v1.json at fa27380, SHA256 **82199b5db91f2cefc578d62d639c48b1445723c937f6a66b03c8a2c6cd2ee2b2**. Includes canonical statuses/channels, role separation, manual intake, diagnosis, opaque sessions, JSON CSRF and retry/version behavior. No asset/RMA/AI candidate endpoint is represented as merged.

The consolidated SRS defines ordered packages, invariants, roles, APIs, additive data changes, failure semantics and acceptance scenarios. Existing packages remain [registry #17](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/17), [technical history #22](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/22), [product service #18](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/18) with [replay fix #27](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/27), and [drafting #20](https://github.com/CodeExplorer430/goldtech-itsm-itam-rma/pull/20) with provenance #23/composition #25. Reconcile each against merged main and its latest reviewed spec before implementation or merge. No later sensitive-role/schema approval is inferred from foundation approval.

Issue #5 remains a candidate backlog; priority/SLA/type assumptions remain unvalidated. Client simulated-AI success and fabricated-QR findings require owner fixes. Runtime DB privileges, backup restoration, interactive client acceptance and actual model qualification remain unresolved; no production deployment is authorized.

## Local documentation verification

`python3 scripts/verify.py --scope bootstrap`, `python3 scripts/export_docs.py --check` and `git diff --check` passed. `python3 scripts/export_docs.py --srs` generated DOCX with Pandoc and PDF through isolated LibreOffice24.2 conversion. `pdfinfo` reports5 pages; all five rendered pages were visually inspected for clipping/readability. The generated DOCX was rendered by LibreOffice for that inspection. These document checks do not establish runtime application acceptance.

Round3 CI follow-up: PR #6 was retargeted to main and merged foundation main into its head, then updated coverage notes at b1a0bc6. Five local CI regression groups, bootstrap, whitespace and redacted Gitleaks passed. Fresh remote CI is required for this updated head; prior b370c30/composite results are historical. Client sources and locks remain absent, so no green current client gates are claimed. SRS/report review is PR #42.
