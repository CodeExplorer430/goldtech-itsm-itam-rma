# Protected-main and autonomous integration policy (proposed)
Date: 2026-11-02. Applies to the private repository `CodeExplorer430/goldtech-itsm-itam-rma`.

## Verified administration state
The authenticated CLI reports repository admin access. On 2026-11-02 the repository API returned active ruleset `main-quality-gates` (ID26365779), targeting the default branch, with no bypass actors, deletion/force-push protection, required PRs and strict required GitHub Actions contexts repository/api/windows. Conversation resolution was enabled and read back. This is actual API state, not a promise that a connector can administer it. Same-account agent comments are advisory; sensitive risk acceptance remains a separate human decision.

The current Dependabot options reference supports every configured ecosystem, including `docker-compose` and `dotnet-sdk`; do not remove those based on older documentation. Required manifests are present on the reviewed backend base. Extend NuGet coverage to backend tests and the desktop directory once its manifests are integrated. Never suppress a vulnerability to make an old-base build pass. This governance PR is stacked on the reviewed backend rather than importing its vulnerable seed into main.

## Recommended 'main' branch ruleset
- Name: `main-quality-gates`; enforcement: **Active**; target: branch `main` only; bypass actors: **none** (where supported).
- Restrict deletions; block non-fast-forward updates / force pushes.
- Require pull request before merging; **0 required GitHub approvals for this single-account agent setup**. AI agents use the same GitHub login, so comments/APPROVE events do **not** constitute independent reviewer identities. Require all review conversations resolved where supported.
- Require status checks **only after they have actually appeared on the exact PR/merge tree**. Required names should be determined from GitHub check-run/job context, not guessed from YAML names. Prefer stable aggregate gates such as `repository`, `api`, `desktop`, `web`, `mobile`, etc. only after verified. If a feature's tests are absent, an explicit missing-coverage gate must fail rather than succeed or be skipped.
- Require branch up-to-date with base, or use a tested merge queue if the plan supports it. Avoid duplicate or unstable check names.
- Do not require signatures, linear history, or deployments until their current availability and compatibility have been checked.
- Do not allow privileged GitHub Actions write tokens to become a silent bypass.
- Review and confirm private-repository plan eligibility/enforcement before relying on the ruleset.

## Automated merge policy
- Autonomous agents may resolve conflicts and merge **only** when the PR targets the correct base, is not draft, all required current-head and merge-tree checks execute and pass, critical/major findings are closed with evidence, review threads are resolved, and a *different agent* has produced an evidence-backed review.
- Same-account reviews are advisory engineering evidence, not GitHub-enforced independent human approval.
- For auth, authorization, privacy, destructive migrations, production infrastructure, or deployment, record a specific human risk-acceptance decision before merge. AI reviewers may produce a risk packet, not impersonate approval.
- Use GitHub's expected head SHA when merging. After merge rerun main CI and verify deployed/packaged artifacts correspond to that merge commit.
- No broad force-pushes, CI disabling, vulnerability suppression, fake tests, or false-success UI paths.
- Resolve an independent task in an isolated worktree without waiting for unrelated PRs; share contracts via immutable fixtures and spec PRs. Do not invent real backend capabilities.

## Order of integration
1. Human sign-off + verified `#1` backend, then merge.
2. Independently reviewed `#6` CI with candidate SHA/test-count/lockfile corrections.
3. Retarget and integrate `#4` WPF, `#2` web/mobile; close superseded `#3` after verification.
4. Review `#11`–`#13` specifications while implementation continues on isolated work packages.
5. Complete Asset/QR/inspection, RMA and AI drafting vertical slices and cross-platform acceptance, recording precise test gaps.

## Dependabot
`.github/dependabot.yml` covers current GitHub Actions, API NuGet, web npm, mobile pub, infrastructure Docker, root Compose and .NET SDK manifests. Schedule is Friday 09:00 Asia/Manila. Security advisories remain urgent; group only non-major version updates. Verify that Dependabot recognizes each ecosystem and that existing directories are indexed; if an ecosystem is unsupported, correct in a follow-up PR without silencing security scanning.

## Review checklist
Each PR must attach: spec/acceptance IDs, changed paths, exact head SHA and base, code review findings, tests actually executed (not skipped), dependency and secret audit, migration/up/down/backups as relevant, screenshots/runtimes for UI, remaining limitations, and a rollback plan. High-fidelity Stitch screens are visual references, not authorization or domain contracts.

Dependency-submission failure41448549406 was traced to NETSDK1100: its Linux-managed restore enumerates the WPF project. Root SDK configuration now permits Windows-target dependency restore on non-Windows hosts. This does not count as native Windows compilation or UI testing; scripts/verify.py still requires native Windows for the desktop gate. No dependency audit was disabled.
