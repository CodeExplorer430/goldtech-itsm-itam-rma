# Git/GitHub governance

- Prefer protected `main`, PRs, required checks, conversation resolution and human review for impactful changes. Configure rulesets after GitHub repo creation; `CODEOWNERS.example` intentionally has no invented members.
- Agents may create topic branches, commits, working PRs and non-protected pushes when their tool permissions explicitly allow. No direct protected pushes, admin bypass, force pushes to shared branches or destructive resets without authorization.
- `git push --force-with-lease` only for an agent-owned branch after verifying upstream state and explicit task need.
- Before commit/PR: inspect full staged diff, run verification, scan secrets, avoid generated noise and confirm docs/contract updates.
- High-risk (auth, migrations, schema, infrastructure, API breaks, AI security, personal data) requires human review before merge.
- Git worktrees and task containers must be scoped; clean only resources owned by the completed task, preserve backups and evidence. Do not indiscriminately prune shared Docker assets.
- Keep CI low-cost: fail fast, path-aware jobs only when safe, caches keyed by lockfiles, modest artifact retention. GitHub Actions third-party actions should be SHA-pinned after verification.
- Report actual branches, SHAs, pushes, PRs, checks, approvals and resource cleanup; do not claim unexecuted actions.
