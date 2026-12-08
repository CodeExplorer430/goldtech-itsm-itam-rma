# Proposed native Windows job for the desktop client (for the CI owner to adopt)

**Status: PROPOSED, not applied.** `.github/**` and `infra/ci/**` belong to the backend/CI owner (PR #6, issue #7); the WPF owner ships the script and the
job text, not the workflow. Until the CI owner applies it, no Windows run of the restore, tests, publish or smoke exists and the status stays
**`NATIVE_WINDOWS_UI_UNVERIFIED`**.

Today the `windows` job in `dotnet.yml` only builds `Goldtech.Desktop.csproj` (compilation). The proposal adds locked restore, the unit tests, a
self-contained win-x64 publish and the automated smoke harness, all through one script so the same command can be run on a developer's Windows machine:

```
pwsh apps/desktop/tools/verify-windows.ps1
```

The script: `dotnet restore --locked-mode` (no opt-out flag), `dotnet build -warnaserror`, unit tests with `--filter 'Kind!=Integration'` and a TRX check that every
executed test passed, publish of app and smoke host (`-r win-x64 --self-contained -p:RestoreLockedMode=true`), the smoke harness with `--demo` (synthetic data),
and `windows-provenance.json` (commit, SDK, OS, sha256 of both publish trees).

## Ready-to-apply job (separate file, e.g. `.github/workflows/desktop-windows.yml`)

```yaml
name: Desktop Windows verification
on:
  pull_request:
    paths: ['apps/desktop/**', 'global.json']
permissions:
  contents: read
concurrency:
  group: desktop-windows-${{ github.ref }}
  cancel-in-progress: true
jobs:
  desktop-windows:
    runs-on: windows-2025
    timeout-minutes: 30
    steps:
      - uses: actions/checkout@3d3c42e5aac5ba805825da76410c181273ba90b1 # v7.0.1
      - uses: actions/setup-dotnet@a98b56852c35b8e3190ac28c8c2271da59106c68 # v6.0.0
        with:
          global-json-file: global.json
      - name: Locked restore, build, unit tests, self-contained publish, automated smoke
        shell: pwsh
        run: ./apps/desktop/tools/verify-windows.ps1
      - name: Upload evidence (screenshots, TRX, provenance)
        if: always()
        uses: actions/upload-artifact@cf430e030ddbb5b0abf93d22962f4752f3646cd9
        with:
          name: desktop-windows-evidence
          path: |
            apps/desktop/TestResults/windows/smoke
            apps/desktop/TestResults/windows/unit.trx
            apps/desktop/TestResults/windows/windows-provenance.json
            apps/desktop/TestResults/windows/*.sha256
          retention-days: 7
```

## Notes for the CI owner
- **Lock files** (`packages.lock.json`, one per desktop project, generated with `EnableWindowsTargeting=true`; `apps/desktop/Directory.Build.props` adds `RuntimeIdentifiers=win-x64`
  so the win-x64 graph is locked too) are verified on Linux only. This job is the first Windows proof. **Do not pass `-p:RestorePackagesWithLockFile=false`** (as
  `scripts/verify-desktop.ps1` and `verify-desktop-integration.py` on PR #6 do): with a lock file present NuGet stops with `NU1005`.
- **Integration tests are excluded here and counted elsewhere.** `Kind=Integration` now includes more than the original 9 tests (ticket workflow plus harness, asset, RMA and AI
  E2E against the composed backend). PR #6's "exactly 9 integration tests" expectation (`--expected 9`) must be updated together with the pinned desktop candidate.
- **What a green run is:** automated, non-interactive evidence on a real Windows host (window creation, resources, Fluent controls, login, queue, workspace, shortcuts, modules in
  demo mode, resize and layout bounds, high-contrast token switch). It does **not** replace a human walkthrough (real keyboard and mouse, 100-150% display scaling, screen
  reader, Windows high-contrast themes). Hosted runners may lack an interactive desktop; if window creation is impossible the job must fail visibly, never skip.
- **Real-backend runs on Windows** would need PostgreSQL and the composed API; they are not part of this job. Backend E2E evidence comes from `tools/composed-backend.sh` on Linux.
