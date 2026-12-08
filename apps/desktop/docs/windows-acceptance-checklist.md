# Windows 11 acceptance checklist (manual)

Status: **not yet run**. Until someone fills this in, the app stays `NATIVE_WINDOWS_UI_UNVERIFIED`.

Setup: run `pwsh apps/desktop/tools/windows-acceptance.ps1`, then start the published app with `--demo`
(`apps\desktop\TestResults\acceptance\<run>\verify\publish\app\Goldtech.Desktop.exe --demo`). Use synthetic data only.
After changing display scaling, sign out of Windows and back in before testing.

Tester: ________  Date: ________  Commit: ________  Windows build: ________

| # | Check | Expected result | Pass | Fail |
|---|-------|-----------------|------|------|
| 1 | Display scaling 125%. Visit queue, workspace, asset repair, RMA and the AI wording editor, window maximized and at minimum size. Run the script again at this scale. | Text is sharp. Nothing is cut off or overlaps; everything is reachable, scrolling where needed. The queue summary stays on screen. Script passes. | [ ] | [ ] |
| 2 | Display scaling 150%. Same walk and script run. | As in check 1. | [ ] | [ ] |
| 3 | Contrast theme **Aquatic**, switched on while the app is open, then app restarted. Same walk plus sign-in. | Colours follow the theme without restart. All text, borders, focus and the selected row are clearly visible. Primary buttons (including **Open workspace** in the command bar) use the theme's highlight colour; no Goldtech blue remains. | [ ] | [ ] |
| 4 | Contrast theme **Desert**. Same as check 3. | As in check 3. | [ ] | [ ] |
| 5 | Contrast theme **Dusk**. Same as check 3. | As in check 3. | [ ] | [ ] |
| 6 | Contrast theme **Night sky**. Same as check 3, then turn contrast themes off. | As in check 3. Turning it off restores the normal light or dark colours. | [ ] | [ ] |
| 7 | Narrator on the work queue: arrow through rows, change the filter, refresh. | Each row is read as ticket number, subject and state. Filter, status box and buttons are named. Loading errors are announced. | [ ] | [ ] |
| 8 | Narrator on the ticket workspace: Tab through, save findings, add a work log, request an AI suggestion. | Each field is read with its label and read-only state. Headings are navigable. Saved/unsaved state and AI status are announced. | [ ] | [ ] |
| 9 | Narrator on RMA: open a case and move through the assessment. | Cases, findings rows, fields and buttons have meaningful names. Status and error messages are announced. | [ ] | [ ] |
| 10 | Keyboard only (mouse unplugged): sign in, pick a ticket, F2, edit, Ctrl+S, Ctrl+Enter, Alt+Q, Ctrl+F, open both modules, AI editor, press Escape during a request, sign out. | Everything works. Focus is always visible, never trapped (including in the ticket grid) and never behind the sign-in screen. Escape cancels the request. | [ ] | [ ] |
| 11 | Wide screen (1920 px or wider), maximized, every page. | Forms keep a readable width; no stretched or detached controls. | [ ] | [ ] |
| 12 | Two monitors with different scaling: drag the window between them in both directions, with the ticket workspace and AI editor open. | The app rescales without blurry text, clipped content or a window larger than the screen. | [ ] | [ ] |

Notes and defects (screenshot per failure, no personal or customer data):
