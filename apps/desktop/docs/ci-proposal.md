# Proposed change to the `windows` CI job (root workflow, owned by the backend/CI owner)

Not applied by the WPF owner: `.github/workflows/dotnet.yml` is outside `apps/desktop/`. Tracked in the issue linked from PR #4.

Today the `windows-2025` job only runs `dotnet build apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj`, which proves compilation. It does not run the desktop
unit tests or any runtime check. Proposed additional steps (keep the existing SHA-pinned `checkout` and `setup-dotnet` with `global-json-file`; pin any new action by SHA per repository policy):

```yaml
      - name: Test desktop Core (mock unit tests; integration tests skip without a backend)
        run: dotnet test apps/desktop/Goldtech.Desktop.Core.Tests/Goldtech.Desktop.Core.Tests.csproj --configuration Release

      - name: Publish desktop and smoke host (win-x64, self-contained)
        run: |
          dotnet publish apps/desktop/Goldtech.Desktop/Goldtech.Desktop.csproj -c Release -r win-x64 --self-contained true -o publish/app
          dotnet publish apps/desktop/Goldtech.Desktop.SmokeTests/Goldtech.Desktop.SmokeTests.csproj -c Release -r win-x64 --self-contained true -o publish/smoke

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
- The harness exits 0 only if every check passed (2 = check failed, 3 = fatal, 4 = watchdog timeout) and writes `result.json` plus PNG screenshots.
- A green run is **automated, non-interactive evidence on a real Windows host** (window creation, resources, Fluent controls, login, queue, workspace, shortcut commands, resize). It does **not**
  replace a human walkthrough on an interactive Windows machine (real keyboard/mouse, 100-150% display scaling, screen readers); that status stays `NATIVE_WINDOWS_UI_UNVERIFIED`.
- Hosted runners may not provide an interactive desktop; if window creation is impossible there, the job should fail visibly rather than skip.
