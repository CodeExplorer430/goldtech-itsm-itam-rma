# Wine compatibility experiment (EXPERIMENTAL, not Windows validation)

**Result: `WINE_VERDICT=PASS` on run 3, as an experiment only.** Wine is not a supported WPF/.NET 10 runtime. This result never changes the native status:
**`NATIVE_WINDOWS_UI_UNVERIFIED`** (no interactive Windows machine or VM has run the app).

Script: `apps/desktop/tools/wine-smoke.sh` (bounded stages, dedicated prefix). Harness: `apps/desktop/Goldtech.Desktop.SmokeTests` (same `Goldtech.Desktop.dll` as the app; separate host exe, not shipped).
Logs, PNGs and `result.json` are in the git-ignored `apps/desktop/TestResults/wine/<run>/` (not committed).

## Environment
Ubuntu 24.04.5 LTS, kernel 7.0.0-42-generic x86_64 (i386 foreign arch enabled), **Wine 11.0** (WineHQ stable, noble), Wayland session with XWayland `:0`, AMD Radeon Vega 8 (radeonsi),
.NET SDK 10.0.403, published `win-x64` **self-contained** (.NET 10.0.14 runtime, 264 files, 148 MB, no trimming/single-file/R2R). Wine reports itself to .NET as "Microsoft Windows 10.0.19045".

## Isolation and cleanup (run 3, `isolation.txt`)
| Check | Result |
|---|---|
| Prefix | fresh `apps/desktop/TestResults/wine/prefix` (script refuses any other path and `~/.wine`) |
| Default prefix `~/.wine` | did not exist before, does not exist after |
| Wine processes before / after (any prefix) | 0 / 0 |
| Home state (`~/.local/share/applications`, `~/.local/share/mime` listing hashes) | identical before and after (`winemenubuilder` disabled per process) |
| Prefix | 1.8 GB, removed after the run; logs kept |
| Installed packages / sudo / winetricks / global Wine config | none |
| DLL overrides | per-process env only: `mshtml`, `winemenubuilder.exe` disabled (no gecko prompt, no desktop entries) |

## Run history (kept for honesty)
1. **Run 1: BLOCKED, self-inflicted.** I had also set `mscoree=` (disables Wine's builtin stub). CoreCLR loads R2R framework assemblies through the OS loader and needs that stub:
   `err:module:fixup_imports_ilonly mscoree.dll not found, IL-only binary "System.Runtime.dll" cannot be loaded`. Not a Wine/.NET limitation; the override was removed.
2. **Run 2: runtime worked, my script misclassified it.** Tier 1 stayed alive 40 s with a non-blank window; the harness reached its last phase (exit 2). The script read lowercase JSON keys from PascalCase output and
   the resize check ignored the Wine desktop size (a 1920-wide request was clamped to the 1440x900 virtual desktop). Fixed: camelCase output, resize expectation clamped to the work area, desktop 1920x1080.
3. **Run 3: PASS.**
4. **Run 4: PASS (repeat).** Re-run after the script was changed to run from its own output directory (Wine had dropped a crash dump, `backtrace.txt`, into the working directory during run 1; it was moved into the ignored run-1 folder). Same outcome (alive 40 s; both harness runs PASS), same isolation results.

## Run 3 results
- **Tier 1 (real shipped `Goldtech.Desktop.exe --demo`)**: alive 40 s, empty stderr, screenshot non-uniform (stddev 0.037); the screenshot shows the real login screen.
- **Tier 2 harness**: @ `LogPixels=96` exit 0, 25 checks = 22 PASS, 0 FAIL, 3 INFO; @ `LogPixels=144` exit 0, same counts. Phases covered: runtime start, WPF application and App.xaml resources, WPF UI dictionaries and design tokens,
  MainWindow creation, Fluent controls (`FluentWindow`, `TitleBar`, `ui:TextBox`), login view, sign-in through the real login view, queue rows in the data grid, row selection, F2 navigation (real key route),
  workspace rendering with a gated Resolve button, registration and execution of F5/F2/Alt+Q/Ctrl+S/Ctrl+Enter/Ctrl+F commands, resize 1000x600 to 1920x1000, non-blank screenshots at four stages.

## Run 5 (2026-11-06, commit `8be6998`, clean tree): PASS (experimental)
Run id `20261106T022416Z` (an earlier same-day run `20261106T021720Z` had a Tier 3 FAIL, see below). Wine 11.0, Ubuntu 24.04.5, .NET SDK 10.0.403, XWayland `:0`.
- Tier 1 (real exe, `--demo`): alive 40 s, empty stderr, screenshot non-uniform (stddev 0.26).
- Tier 2 demo harness: LogPixels 96 and 144 both exit 0, 34 PASS / 0 FAIL / 4 INFO each. `dpiScale=1.00` in **both**: 150% is still **not exercised**.
- Tier 3 real-API harness against the frozen candidate `383d2df` (throwaway PostgreSQL, fake model): exit 0, 26 PASS / 0 FAIL / 1 INFO.
- Isolation: fresh prefix (1.8 GB) removed; `~/.wine` absent before and after; 0 Wine processes before and after; `~/.local/share/{applications,mime}` listing hash unchanged; no packages, sudo, winetricks or global config. Backend, container and temporary worktree removed.
- Earlier run `20261106T021720Z`: Tier 3 FAIL (queue, assets, cases empty, Q5 focus) because the fresh backend held no data. The Tier 3 tier needs the integration tests to seed it first (order in `evidence.md` "Reproduction"). Not a client regression; after seeding the same build passes. A 429 login-rate-limit hit one `ComposedHarnessTests` test in the seeding run and passed on retry after the window.

## Run 6 (2026-12-08, commit `7c40ca4`, clean tree): PASS (experimental)
Run id `20261208T051852Z`. Wine 11.0, Ubuntu 24.04.5, .NET SDK 10.0.403. Demo data only; Tier 3 real API **not run**.
- Tier 1 (real exe, `--demo`): alive 40 s, screenshot non-uniform (stddev 0.26).
- Tier 2 harness: LogPixels 96 and 144 both 49 PASS / 0 FAIL / 4 INFO, covering 1000/1280/1920 widths, compact rail, dark and high-contrast tokens. `dpiScale=1.00` in both: 150% still **not exercised**.
- Isolation: fresh prefix removed, `~/.wine` absent before and after, 0 Wine processes after.

Failures found and fixed on the way the same day:
- `20261208T050136Z`, crash at first layout (`XamlParseException: Cannot find resource named 'Wpf.Ui.Controls.SymbolIcon'`): a new style was `BasedOn` a WPF UI default style that does not exist. The `-warnaserror` build and unit tests passed, so only a runtime launch catches this.
- The F2 check failed intermittently: the window has real focus on a live desktop and `KeyBinding` matches against physically held modifiers (observed `Shift`). The harness now waits for release. Do not type while a run is on screen.
- The "Internal asset repair" nav icon (`DesktopTower24`) rendered blank; replaced with `Wrench24`.
- Screenshots had omitted the window background, which made dark mode look broken; the harness now renders the window.

## Run 7 (2026-12-08, same code, real API): PASS (experimental)
Run id `20261208T053013Z`. Demo harness as in run 6; Tier 3 against PR #44 `fac3e81` (fake model): 38 PASS / 0 FAIL / 1 INFO.
The run before it, `20261208T052428Z`, was blocked on a host at load average 22 (blank Tier 1 screenshot, `Win32Exception` creating a window); it passed unchanged once load dropped.

## Limits that matter
- **150% scaling was NOT exercised.** With `LogPixels=144` WPF still reported `dpiScale=1.00 (96 ppi)`, so both runs rendered at 100%. Per-monitor DPI behavior is unverified everywhere.
- Chorded shortcuts were verified by registration + command execution, not OS-level keystrokes (synthesized key events cannot carry modifier state). Only unmodified F2 went through the real routed-input path.
- Wine's display, fonts and compositor differ from Windows. Earlier runs showed Unicode status glyphs as empty boxes; status is now a Fluent icon plus text. Mica/backdrop is not captured.
- Demo ticket ids all rendered as `00000000` (my synthetic GUIDs shared their first 8 digits); fixed in `DemoTicketApi`.
- Screenshots come from WPF `RenderTargetBitmap` (software) and one X11 capture; they do not prove GPU rendering on Windows.
- Synthetic in-process demo data only; no network, no backend, no company data.

## Why this is still not Windows evidence
Wine re-implements Win32; .NET 10 WPF is only supported on Windows. A pass shows the app is not trivially broken and gave useful regressions (ids, glyph fallback), but accessibility, real keyboard/mouse input, DPI scaling, and GPU rendering remain unverified until the same harness and a human walkthrough run on Windows.
