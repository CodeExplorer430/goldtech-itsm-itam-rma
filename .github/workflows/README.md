# CI verification

The bootstrap workflow checks repository structure and policy markers. The backend workflow restores locked dependencies, checks formatting, builds and runs backend tests against an isolated PostgreSQL 18 service, and rejects dependency vulnerability findings. SDK selection comes from `global.json`; checkout and setup-dotnet actions are pinned to commits verified through the GitHub API on 2026-11-01.

The Windows job compiles the WPF project on a native Windows runner. Compilation alone does not prove UI behavior. Web and mobile gates require coordination with their owners and their dependency lockfiles/native runners; this backend change does not claim client acceptance.

Run backend verification with `python3 scripts/verify.py --scope api` and `ConnectionStrings__Database` set to a disposable PostgreSQL database. Integration tests may change that database. Never point this gate at an operational database. Synthetic CI database credentials authorize only the ephemeral workflow service.

A workflow definition is not execution evidence. Inspect the actual GitHub run and retain its URL and exact result in the change's evidence log before claiming success.

## Round 3 integration status (2026-11-06)

Foundation PR #1 merged to main at fa27380fa05fa65c98fa3973668ac4ebda01efbc.
Main-push runs42149362398 and42149362326 passed backend/PostgreSQL, HTTPS
smoke, dependency audit, WPF compilation and bootstrap/secret checks. The user's
exact-head pilot decision is recorded on PR #1; it is not an agent human review.

This CI branch is now based on that merged main. Client verification remains
blocked on actual client source and dependency locks being integrated through
owner PRs. Do not weaken the event-tree gates or replace them with a frozen
composite. Windows Core unit tests, WPF compilation and automated smoke have
separate jobs; desktop HTTP/PostgreSQL integration remains on Linux. Windows
PostgreSQL integration and interactive UI acceptance are not claimed. React
TypeScript/Vitest and Flutter analyzer/widget gates require their committed locks.
Toolchain and scenario inventories remain explicit in the existing scripts.
