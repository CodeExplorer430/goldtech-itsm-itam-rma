# Synthetic cloud staging review

## Review basis

Live main at capture is `ba6abd9ea8b9f4a670720752a8acbda83f2eea54`. Its five push workflows completed successfully. The exact current staged heads and the current human security decision packet are recorded in [backend-current-staging-2026-12-08.md](backend-current-staging-2026-12-08.md). The older [backend acceptance snapshot](backend-2026-12-08.md) describes a superseded main SHA and is historical only.

## Decisions to record

| Decision | Evidence and requested scope |
| --- | --- |
| Authentication and exposure | An eligible human reviewer must assess the opaque session scheme, browser origin and CSRF rules, bearer revocation, trusted proxy selection, and login limits before the Render service is exposed. Miguel authorized synthetic free-tier staging subject to release gates. The separate technical approval remains open. |
| Requester visibility | Miguel selected intake, lifecycle status and resolution for requesters. PR #77 implements this on head `a12a810`; tests cover cross-user/technical detail redaction and replay responses. Eligible human security/schema review remains pending. |
| Managed database | Review the direct and pooled connections and the non-owner runtime role on the disposable Neon branch. Bind durable migration to the actual target and a restore-tested preflight archive. The synthetic staging decision gives no authority to destroy existing records. |
| External inference | Fictional inputs and included capacity only. Hugging Face CLI authentication succeeds and reports a zero prepaid balance. Included capacity and inference permission remain unverified. Keep the provider disabled pending evidence and independent model review. |

## Operator release checklist

1. Verify current GitHub source, required checks, exact deployable image digest, and scan of that digest. Main's Caddy image has the historical two high findings; the local ASP.NET-served candidate image removes Caddy and its refreshed Trivy scan reports 0 critical/high, 58 medium and 5 low. Rebuild and rescan the final-main image before release.
2. Verify the protected GitHub environment, eligible reviewer, Render service and workspace, free quota and no-charge behavior. Keep production credentials outside the workflow.
3. Confirm the same Neon project, branch and database in the backup, restoration, migration and application settings. Runtime access must be non-owner with explicit grants and TLS hostname verification. Run a post-migration role and readiness check.
4. Capture observed HTTPS smoke, session revocation, cross-user isolation, requester visibility, and identity-neutral health results. Verify release rollback against the current schema before the demo.
