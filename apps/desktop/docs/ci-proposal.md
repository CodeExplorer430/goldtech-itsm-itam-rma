# Proposed change to the `windows` CI job (root workflow, owned by the backend/CI owner)

Not applied by the WPF owner: `.github/workflows/dotnet.yml` is outside `apps/desktop/`. Tracked in the issue linked from PR #4.

Today the `windows-2025` job only runs `dotnet build apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj`, which proves compilation. It does not run the desktop
unit tests or any runtime check. Proposed additional steps (keep the existing SHA-pinned `checkout` and `setup-dotnet` with `global-json-file`; pin any new action by SHA per repository policy):

```yaml
      - name: Locked restore of all desktop projects
        run: dotnet restore apps/desktop/Goldtech.Desktop.slnx --locked-mode

      - name: Test desktop Core (mock unit tests; integration tests skip without a backend)
        run: dotnet test apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj --configuration Release --no-restore

      - name: Publish desktop and smoke host (win-x64, self-contained)
        run: |
          dotnet publish apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o publish/app
          dotnet publish apps/desktop/Goldtech.Desktop.SmokeTests/Goldtech.Desktop.SmokeTests.csproj -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -o publish/smoke

      - name: Automated runtime smoke (hosted runner, non-interactive, synthetic demo data)
        run: publish/smoke/Goldtech.Desktop.SmokeTests.exe --demo --out smoke-results --expect-scale 1

      - name: Upload smoke evidence
        if: always()
        uses: actions/upload-artifact@<pinned-sha>
        with:
          name: desktop-smoke-results
          path: smoke-results
```

Notes
- **Dependency locks** (`packages.lock.json`, WPF-owned, one per desktop project, generated with `EnableWindowsTargeting=true`; `apps/desktop/Directory.Build.props` enables them and adds `RuntimeIdentifiers=win-x64` so the win-x64 graph is locked too). Verified on Linux: `dotnet restore --locked-mode`, `dotnet publish -r win-x64 --self-contained -p:RestoreLockedMode=true`. Not yet verified on a Windows runner; the CI run is that proof.
- **Do not pass `-p:RestorePackagesWithLockFile=false`** (as `scripts/verify-desktop.ps1` and `verify-desktop-integration.py` on PR #6 do): with a lock file present NuGet fails with `NU1005`. Use `--locked-mode` for restore instead.
- The harness exits 0 only if every check passed (2 = check failed, 3 = fatal, 4 = watchdog timeout) and writes `result.json` plus PNG screenshots.
- A green run is **automated, non-interactive evidence on a real Windows host** (window creation, resources, Fluent controls, login, queue, workspace, shortcut commands, resize). It does **not**
  replace a human walkthrough on an interactive Windows machine (real keyboard/mouse, 100-150% display scaling, screen readers); that status stays `NATIVE_WINDOWS_UI_UNVERIFIED`.
- Hosted runners may not provide an interactive desktop; if window creation is impossible there, the job should fail visibly rather than skip.
