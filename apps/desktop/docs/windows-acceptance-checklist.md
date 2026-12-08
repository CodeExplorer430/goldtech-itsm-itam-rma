# Windows 11 acceptance checklist (manual)

Status: **not yet run**. Until someone fills this in, the app stays `NATIVE_WINDOWS_UI_UNVERIFIED`.

Setup: run `pwsh apps/desktop/tools/windows-acceptance.ps1`, then start the published app with `--demo`
(`apps\desktop\TestResults\acceptance\<run>\verify\publish\app\Goldtech.Desktop.exe --demo`). Use synthetic data only.
After changing display scaling, sign out of Windows and back in before testing.

Checks 16 and 17 need a second build that approves the staging origin; the default build connects only to this computer:
`dotnet publish apps\desktop\Goldtech.Desktop\Goldtech.Desktop.csproj -c Release -r win-x64 --self-contained true -p:RestoreLockedMode=true -p:GoldtechApprovedApiOrigins=https://<staging-host> -o <empty folder>`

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
| 13 | Type a work log, then close the window; repeat with **Sign out**; repeat with Windows **Sign out** from the Start menu. Answer No, then Yes. | Each asks before discarding. No keeps the text; Yes discards it. Windows sign-out is held while the question is open. | [ ] | [ ] |
| 14 | Explorer (large and small icons), taskbar, Alt+Tab, window corner. | The gold Goldtech "G" is shown everywhere, readable at the small sizes. | [ ] | [ ] |
| 15 | **About** from the sign-in screen and from the status bar; close it with Escape. | Product name, version, commit, server host and "not code-signed". Focus returns to where it was. | [ ] | [ ] |
| 16 | Using the build made for staging (see Setup): put `goldtech.settings.json` with the staging `apiBaseUrl` beside the exe and sign in; then try an `http://` address, and another `https://` host. Last, put the staging file beside the default build. | The sign-in screen shows the staging host. Each other case stops the app with a clear message; for another host or the default build it says this build does not allow that server. | [ ] | [ ] |
| 17 | Against staging after it has been idle: sign in. | A bar shows; after about 8 s a notice says it is still waiting and that an idle server can take a minute to start. **Cancel sign-in** works. No second request is sent. | [ ] | [ ] |
| 18 | Run as a standard (non-administrator) user from an unzipped folder. | Starts without elevation. SmartScreen may warn because the build is unsigned. | [ ] | [ ] |
| 19 | Restart banner. Needs a developer, because no user action causes an error on purpose: run `--demo` under the Visual Studio debugger, type a work log, then three times (more than 10 s apart) break, run `System.Windows.Application.Current.Dispatcher.BeginInvoke(new System.Action(() => throw new System.Exception()))` in the Immediate window, continue and close the message box. Have Narrator on. Then sign out. | No banner after the first two errors. After the third a banner says to copy unsaved text and restart, and Narrator announces it (at once or when the message box closes). It has no close button, the typed text can still be selected and copied, and it stays on the sign-in screen. The app keeps running. | [ ] | [ ] |
| 20 | Ticket workspace, resolution card: look above the **Resolution summary** box, then Tab into it with Narrator. Repeat at minimum window size and with one contrast theme. | "The requester will see this text." is fully visible above the box, and Narrator reads it as the box's help text. | [ ] | [ ] |

Notes and defects (screenshot per failure, no personal or customer data):
