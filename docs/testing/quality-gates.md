# Testing and verification gates

## Current bootstrap

`python3 scripts/verify.py --scope bootstrap` validates required files, syntax-like project structures, XML/JSON, ZIP hygiene if available, and known unsafe files. It **does not** compile all platforms or prove operational integration.

## Minimum full gates once environment is ready

- API: `dotnet restore`, `dotnet build -c Release`, `dotnet test` with unit/API integration tests; add real Postgres migration/transaction/concurrency tests.
- Web: commit `package-lock.json`, then `npm ci`, `npm run check`, component/e2e tests after feature delivery.
- WPF: real **Windows** `dotnet build`, UI smoke/navigation/binding tests; review theme and print layout.
- Flutter: generated Android runner, `flutter pub get`, `flutter analyze`, `flutter test`, emulator/device QR and HTTPS tests.
- Security: dependency/secret scanning, authorization tests, safe attachment tests and audit metadata verification.
- AI: JSON structure, locked-field invariants, prompt injection, uncertainty/negation, privacy/access and timeout fallback tests.
- CI: inspected logs, no unresolved warnings. Waive only identified unavoidable upstream issues with written human approval and expiry.

Never alter a legitimate failing test to hide a bug. Post actual executed commands/results in PRs and the evidence register. Do not claim production-ready based on scaffolds.
