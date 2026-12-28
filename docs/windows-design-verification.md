# Windows design verification

The numbers below refer to the [Windows design audit](windows-design-audit.md). The app and the opt-in test host were built for Windows x64 Release. The production app ran with isolated guest profiles, the visual catalog fixture and a silent local video. The native host used production XAML with test accounts, synthetic release data, simulated player controls and injected failures.

## Original audit results

| Check | Result |
| --- | --- |
| Release solution and native host | Both built with zero warnings and errors |
| Release test suite | 1,142 passed, 0 failed, 0 skipped |
| WinUI interactions and appearance | 458 passed across ten runs |
| Windows settings, update settings and release offer | 180 layouts passed across 30 locales at two window sizes |

## What changed and how it was checked

| Audit | Implementation | Evidence |
| --- | --- | --- |
| 01 | Keep valid logical caption insets through minimize and restore. Use the same geometry for hit testing. | Restoring the running app kept Profile centered at x=1098, to the left of Minimize. The navigation host rejected a transient zero measurement. |
| 02 | Reuse the active search box below the caption when space or text size requires it. Preserve the full accessible name. | Resized from 386 to 296 effective pixels with an active filter. Typing and Backspace updated results without leaving Discover. The host also exercised a tall field. |
| 03 | Save explicitly. Cancel, Escape and light dismissal discard edits. Canceling a preview restores the draft. | English and Arabic Settings tests covered save failures, retry, discard, bulk preview and navigation with pending edits. Escape closed the real dialog. |
| 04 | Confirm repository removal with the display name, script count and loss of settings. Focus Cancel. | The profile checks exercised cancellation, dismissal, failed writes and persistence across restart. |
| 05 | Keep playback and sync warnings in separate shell notices. Retry manual sync and track failed writes by title or episode. | Injected a sync failure, retried through the action button, navigated with a save warning and checked unrelated successes, repeated failures and new failures. Coordinator tests cover joining queued work. |
| 06 | Handle unconsumed Back commands at the window and return focus to the originating poster. | Opened the second filtered poster, opened Settings from Profile, pressed Escape and Alt+Left, then pressed Enter. The same title reopened. |
| 07 | Expose selection through UI Automation and keep navigation widths stable. Support arrows in the row and sidebar. | Navigation checks queried the selection provider and measured both layouts in English and Arabic. The running app exposed the active destination as selected. |
| 08 | Use one tab stop with day and week arrows. Keep selection separate from focus. | Verified December 31 to January 1 and Enter in the app. Native checks covered leap day, week navigation, empty dates and refresh. |
| 09 | Measure Discover columns from the viewport and use a compact row when scaled text needs more room. | The grid produced 2, 2, 3, 3, 5 and 6 columns at 320, 386, 540, 640, 960 and 1280 effective pixels. Verified the 386 layout visually. |
| 10 | Keep 40 × 40 targets fixed, animate the inner indicator and pause during interaction. | Motion checks measured hit targets, rapid reversals, compact controls and reduced motion. |
| 11 | Increase small label sizes and give artwork captions and calendar counts dedicated backgrounds. | Checked primary, secondary and muted foreground contrast on solid surfaces in all twelve profile palettes. Inspected the time badge over a local thumbnail. |
| 12 | Map shared surfaces, fields, text, errors, selections and playback controls to Windows contrast colors. | Passed synthetic light and dark system color pairs and restored all profile palettes. |
| 13 | Enforce credential rules before submission, associate errors with fields and announce failures. | Native tests covered blank input, existing short passwords, registration limits and rejected PIN recovery. |
| 14 | Localize consequential profile, plugin, download, tracking and calendar text. | All 30 resource sets passed validation. Expanded names and mixed-script IDs were preserved. Inspected sample Arabic, Turkish and German dialog renders. |
| 15 | Separate blocking load, refresh, empty and failed states. | Delayed the catalog store, injected a read failure and retried to an empty result. A second check kept cached titles visible during refresh. |
| 16 | Preserve guest identity and chat position and provide safe confirmation actions. | The player host exercised guest changes, older chat messages and canceling room and guest confirmations. |
| 17 | Let focused volume arrows reach boost levels. Show confirmed seeks and disable unsupported actions. | Tested keyboard volume and mute restoration, rejected seeks, unavailable jumps and a real Flyleaf source over loopback HTTP without range support. |
| 18 | Separate profile preferences from video-specific settings and put Escape guidance on the restore action. | Exercised a second file, renderer status, open menus, player lock, fullscreen and picture in picture. |
| 19 | Use the system double-click interval and separate hold gestures. | Tested 150, 350 and 490 ms intervals and both play states. A real double-click entered fullscreen while playback continued. |
| 20 | Search Windows and update preferences from Settings. Preserve the current draft, section and return focus. | English and Arabic tests followed tray, motion and update links, cleared searches and returned to the original settings. |
| 21 | Keep Play or Resume primary when available. Give Details the primary treatment otherwise. | The local clip showed Resume at 00:21 next to a secondary Details button and resumed at that time. Catalog titles retained primary Details. |
| 22 | Share 4-unit control corners, 8-unit overlay corners, utility type styles and 40-unit footer actions. | The dialog matrix checked clipping, reading direction, horizontal overflow, scrolling and footer sizing. |
| 23 | Release display wake while minimized or hidden and reacquire it for visible playback. | A fake wake adapter covered pause, tray hiding, minimize, restore, picture in picture, failed requests and cleanup. |

## Repeating the checks

Run `dotnet build Nuvio.slnx -c Release` and `dotnet test tests/Nuvio.Tests -c Release` on Windows. Use the [isolated native host instructions](design-checks.md#repeat-the-dialog-checks) for the layout matrix. With the same host binary, run each option separately and read `player-checks.txt` before the next run. The current counts include the [Liquid Glass gallery](design-system.md) and additional checks for navigation, glass surfaces and caption positioning.

| Native option | Checks |
| --- | ---: |
| `--check-routes` | 34 |
| `--check-design-system` | 54 |
| `--check-motion` | 86 |
| `--check-profile-restore` | 26 |
| `--check-player-controls` and `--check-player-controls-rtl` | 61 each |
| `--check-navigation` and `--check-navigation-rtl` | 75 each |
| `--check-updates` and `--check-updates-rtl` | 24 each |
| `--check-windows-shell` | 7 |

## Coverage limits

The remaining manual checks are Narrator speech, physical touch, switching Windows contrast themes and text scaling during use, cross-monitor DPI changes, and an actual display sleep cycle. Live account sync, party services and hardware RTX processing were simulated or exercised through test adapters. Localization checks cover resource presence, formatting and the three dialog layouts. They do not establish translation quality on every screen.
