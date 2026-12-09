# Stitch design to WPF mapping (shell, Technician Work Queue and Ticket Workspace)

Source: Stitch project `projects/14363084877241650126` "Goldtech Enterprise Fluent System" (last updated 2026-11-01T19:40Z).
Treated as approved on the user's instruction; Stitch metadata carries no approval record. Stitch is a visual/interaction concept, not
WPF source and not business policy (`DESIGN.md`, `07-implementation-handoff.md`). Generated HTML was **not** translated; screenshots, the
screen briefs and the token table were used.

| Stitch artifact | Screen/file id | Used for |
|---|---|---|
| D-T1 Technician Work Queue (light / dark) | `b6cdbba5b25443d0abd0a377c787fef1` / `29e22779208d4945aee6511e2cd1da20` | `QueuePage.xaml` |
| D-T2 Ticket Service Workspace (light / dark) | `a27078b9fd304c72aa92ac462a4e06fd` / `cf5a2386bc564f2889cd8657f6a19726` | `WorkspacePage.xaml` |
| DESIGN.md | `files/916555432685647609` | tokens, type, spacing, rules |
| 05-wpf-workbench.md, 07-implementation-handoff.md | `files/916555432685648635`, `files/916555432685648343` | scope, gap-report requirement |
| D-T3 AI review (light / dark / error) | `7e8a9f8ddea6475fa2485553d9b872e5` / `3c3d0f9e1cf944a6b2e5c9a93637af96` / `a6fb8930e0754b0fb51edb0452b46d46` | [design-ai-documentation.md](design-ai-documentation.md) |
| D-T4 RMA assessment (light / dark) | `e9644efd3faf4e769ebc9180d3ac4881` / `3ec7d73d83474f79a77a1eb22e163549` | [design-rma-assessment.md](design-rma-assessment.md) |
| D-T5 component trace (light / dark) | `8a1da60c65f04f4ba05edeee8408308b` / `7f46208e0e6a4ad3aec05e8fccede3bf` | [design-asset-repair.md](design-asset-repair.md) |
| `goldtech-logo-reference.png` | file `11504508512773994673` | first mark crop; now replaced, see Shell, branding below |

The project holds no separate desktop login, navigation-shell, empty or loading screens; those follow the DESIGN.md rules.

## Tokens (`Goldtech.Desktop/Themes/Tokens.xaml`)
`Brush.*` resources carry the DESIGN.md light tokens (primary `#13548F`, canvas `#F5F8FC`, surface, border, status colors, focus).
They are **proposal values, not official brand colors** (DESIGN.md says so). Measured contrast (WCAG ratio, computed): text.primary on canvas 11.88,
text.secondary on canvas 5.21, primary on white 7.80, danger 5.64, success 5.68. The proposed warning `#A56713` is only 4.62 on white, so text uses
a darker `#8A5600` (6.16 on white, 5.59 on its soft background). Status is always text + Fluent icon, never color alone.

Dark tokens (`Themes/Tokens.Dark.xaml`) come from the Stitch design system "Fluent Dark Diagnostic Workbench" and follow the Windows app theme;
high contrast wins over both. Danger uses `#FFB4AB`, not the proposed `#F44747`, which misses 4.5:1 on cards. A unit test checks AA contrast for
light and dark text pairs. Gold marks the logo, the current navigation entry and the unsaved dot only; it never signals a warning.

## Shell, branding, responsive layout and motion
- Logo: only the gold mark is embedded; the wordmark is themed text. `tools/make-brand-assets.sh` crops the mark from the supplied 1254 px raster `apps/web/public/brand/goldtech-logo.png`; all icon frames (16 to 256 px) are downscales, with alpha raised below 40 px so the dots stay visible. These are raster derivatives, not a vector or official logo; **a vector brand file is still needed.** Explorer and taskbar rendering are not verified on Windows.
- About: status bar button and a button on the sign-in screen (the overlay traps Tab, smoke check `Q9.tab.login`, so the status bar one cannot be reached there); version, source commit, server host, demo mode and the unsigned state.
- Navigation: 220 px rail with Fluent icons, gold current-page bar and `AutomationProperties.ItemStatus`; below 1180 px window width it shows icons only, keeping names and tooltips.
- Command bar: page title plus the actions valid on that page. Alt+Q has no command-bar button; the rail and key binding cover it.
- Window minimum 1000x600, the smallest size at which both columns of the queue and RMA pages stay usable.
- Motion: one 120 ms page fade, off when Windows animations are off. Nothing animates while typing.

## D-T1 Work Queue -> `QueuePage.xaml` + `MainWindow.xaml`
| Design element | WPF | Status |
|---|---|---|
| Title bar, logo, version, station, tech chips | `ui:TitleBar` mark + title; user label in command bar | Partial. Station/bay/tech-name chips: no domain or API source |
| Command bar Refresh F5, Queue view Alt+Q | Refresh button, rail entry, `KeyBinding`s | Done |
| New Note Ctrl+N, Print Report Ctrl+P | Ctrl+Enter adds a work note in the workspace; print is a later package | Adapted / deferred |
| PXE link, Quick Config | none | Dropped: no specified integration |
| Left navigation (Work Queue, Ticket Workspace, AI Note Review, Product RMA, Component Trace, System and Bay) | rail: Work queue, Ticket workspace, Internal asset repair, RMA technical assessment | Adapted. AI note review lives inside the workspace; "Diagnostic Tools / Calibration / Station Lock" have no spec |
| Search filter, Status filter | `ui:TextBox` + `ComboBox`, applied client-side to loaded tickets | Done (labelled as loaded-tickets only: the API has no filter parameters) |
| Type, Priority, Tech filters; Assign to Me Shift+A | none | Not in contract (no ticket type or priority). Queue is already the user's tickets; assignment is Supervisor-only on the API |
| Grid: Case ID, Subject, State, Source, Created | `DataGrid` (compact, read-only, single select) | Done. Missing columns Type, Priority, Asset tag, Workflow stage, Age have no API field. RMA rows deferred |
| Detail pane: id, title, state, reported symptoms | summary card bound to the selected row | Done |
| Linked hardware asset card (model, custodian, warranty) | none | Not available: no asset endpoint for WPF yet; warranty is out of scope |
| Bench telemetry (POST LED, rails, multimeter) | none | Dropped: hardware integration is not specified |
| "AI Diagnostic Co-Pilot" suggesting a diagnosis | none | **Rejected**: AI is human-reviewed drafting only and must not diagnose (AGENTS.md, ADR-0004). The permitted contextual AI note editor is a later package |
| Open Ticket Workspace (F2 / Enter) | button + F2 | Done (Enter not bound) |
| Add Note Alt+N, Transfer Ctrl+H, Route Slip | none | Not in contract / scope |
| Status bar (bay, multimeter, PXE, scaling) | queue summary text | Adapted |

## D-T2 Ticket Workspace -> `WorkspacePage.xaml`
| Design element | WPF | Status |
|---|---|---|
| Save Changes Ctrl+S | Save findings (Ctrl+S) | Done |
| Move to Component Replacement, Print Tech Report, Review Note with AI, Assist with AI | none | Later packages |
| Diagnostic Hold chip / Release Hold | none | No hold concept in the contract |
| Header: id, category, status chip, requester name and location, priority, assigned tech name | id, status pill (icon + text), work cycle, title | Partial: names, category, priority absent from contract (ids only) |
| Original Reported Symptom (verbatim, unedited) | read-only mono card | Done. "Intake hash" not in contract |
| Technician Diagnostic Findings: tools-executed table | free-text findings + diagnosis **evidence** field | Adapted: no structured tool-run data in the contract |
| Verified Technical Fault Diagnosis ("Draft Assessment", verified by) | Verified diagnosis card (summary, new diagnosis + evidence) | Done; "verified by" shows time only |
| Work Log and Audit Trail, Ctrl+Enter commit | work-log cards + expander with full audit history | Done. "Auto-saved locally" not implemented (no local draft persistence by design) |
| Asset Telemetry, Bay interfacing telemetry | none | Not available / dropped (see above) |
| Workflow Action Transitions (Component Swap, Escalate to Dell OEM) | Start work, Resolve (server-gated); separate "Completed work" card | Done for Start/Resolve. OEM dispatch is outside the system; component swap is a later package |

Cross-cutting: both designs separate reported symptom, preliminary findings, verified diagnosis, work performed and completed work; the WPF views keep that separation.

## Decisions and limits
- Navigation uses simple buttons, not WPF UI `NavigationView`: its page/service wiring cannot be verified without a Windows host; swap later behind the same `ShellViewModel` section state.
- Cards are a shared `Border` style, not extra UI libraries. Fonts: Segoe UI Variable via WPF UI defaults, Cascadia Mono/Consolas for ids and verbatim text.
- The smoke harness checks clipping at 1000, 1280 and 1920 widths under Wine. Native Windows layout and 125/150% scaling are **not verified**: no Windows display was available.
- Keyboard: F5, F2, Alt+Q, Ctrl+S, Ctrl+Enter, Ctrl+F. Controls carry `AutomationProperties.Name`; screen-reader behavior is untested.
