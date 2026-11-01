# CI verification

The bootstrap workflow checks repository structure and policy markers. The backend workflow restores locked dependencies, checks formatting, builds and runs backend tests against an isolated PostgreSQL 18 service, and rejects dependency vulnerability findings. SDK selection comes from `global.json`; checkout and setup-dotnet actions are pinned to commits verified through the GitHub API on 2026-11-01.

The Windows job compiles the WPF project on a native Windows runner. Compilation alone does not prove UI behavior. Web and mobile gates require coordination with their owners and their dependency lockfiles/native runners; this backend change does not claim client acceptance.

Run backend verification with `python3 scripts/verify.py --scope api` and `ConnectionStrings__Database` set to a disposable PostgreSQL database. Integration tests may change that database. Never point this gate at an operational database. Synthetic CI database credentials authorize only the ephemeral workflow service.

A workflow definition is not execution evidence. Inspect the actual GitHub run and retain its URL and exact result in the change's evidence log before claiming success.
