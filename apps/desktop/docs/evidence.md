# Desktop verification evidence

Date: 2026-11-01. Host: Ubuntu, .NET SDK 10.0.403. Local SDK override: untracked `apps/desktop/global.json` (`rollForward: latestFeature`).

| Check | Command | Result |
|---|---|---|
| Core unit tests (mocked) | `dotnet test Goldtech.Desktop.Core.Tests -c Release` | PASS: 21 passed, 0 failed |
| Format | `EnableWindowsTargeting=true dotnet format Goldtech.Desktop.slnx --verify-no-changes` | PASS (exit 0) |
| Linux cross-target build incl. WPF XAML compile | `EnableWindowsTargeting=true dotnet build Goldtech.Desktop.slnx -c Release` | PASS: 0 warnings, 0 errors. NOT a Windows test |
| Repo bootstrap | `python3 scripts/verify.py --scope bootstrap` | PASS |
| Native Windows build | CI `windows` job | PENDING (see PR checks) |
| Windows runtime/UI smoke (startup, navigation, queue load, editing, error states) | none | NOT RUN: coverage gap |
| Real backend end-to-end | none | NOT POSSIBLE: no ticket endpoints exist |
| Wine | none | NOT ATTEMPTED |
