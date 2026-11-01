# Contributing

1. Read `AGENTS.md` and the active feature specification.
2. Reserve a module/worktree in `docs/engineering/team-ownership.md` before parallel agent work.
3. Open a branch named `feat/<spec-id>-topic`, `fix/<topic>` or `docs/<topic>`; never push directly to protected `main`.
4. Write/revise `spec.md`, `plan.md`, and `tasks.md` for behavior changes; record ADRs for architecture changes.
5. Implement only assigned files, with tests for valid/invalid/forbidden/concurrent cases when relevant.
6. Run appropriate verification, inspect diffs, avoid secrets, and submit a PR using the template.
7. Do not merge security, database, contract or infrastructure changes without human review. Prefer Conventional Commits.
8. Preserve test evidence; cleanup owned temporary resources, with dry run for destructive actions.

See `docs/engineering/git-governance.md` and `docs/testing/quality-gates.md`.
