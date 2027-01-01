# WinUI design checks

For the current resources, component examples and gallery, see the [WinUI design system](design-system.md). Run `./tools/Show-DesignSystem.ps1 -Check` to verify the gallery and capture a fresh reference image.

The earlier Windows 11 pass used the app at `41a72ac` and 150% display scaling. The [roadmap](roadmap.md#visual-acceptance) links the pinned desktop tokens, type scale and motion rules. The [reference gallery](reference/README.md) keeps earlier side-by-side comparisons. This pass covers specific screens and states. The full visual matrix remains open.

## Current interaction checks

The production [dialog helper](../src/Nuvio.Desktop/DialogPresentation.cs) keeps the card below the measured title bar. In Settings, **Save** commits the profile draft. **Cancel**, Escape and clicking outside discard it. Escape in a populated search field clears the query first. Canceling an import or reset preview restores the previous draft. Only **Apply import** or **Apply defaults** commits the preview. With unsaved edits, choosing Sync now, sign out or add-ons prompts you to save, discard or return to editing.

The [profile palette](../src/Nuvio.Desktop/Settings/ProfileAppearance.cs) uses a default surface of `#0C0D11`, an elevated surface of `#1A1B20`, a card color of `#26282F` and an accent of `#FFFFFF`. Pure black is still optional. Across the twelve palettes the lowest solid-color contrast is 7.27∶1 for text on accents and 6.91∶1 for muted text on the three base surfaces. These figures exclude imagery and transparency.

Use the [native host](../tests/PlayerControls.Native/Controls.targets) built below. Run each option separately and read `player-checks.txt` before starting the next one. The list pairs each audit item with the behavior to check. Live services, system high contrast, text scaling and screen-reader output need separate visual and accessibility passes.

| Audit | Area | Expected behavior |
| --- | --- | --- |
| 1 | Collections | Save and Enter commit a typed collection or folder once. |
| 2 | Search | Filters scroll out of the way and the first poster is reachable at 541 × 339. |
| 3 | Back | Returning from a player or child page preserves the parent location, selection and focus. A direct local resume returns to Home. |
| 4 | Defaults | Cancelling a reset keeps the prior preferences. Only Apply defaults accepts the preview. |
| 5 | Add-ons | Configurations on one host have distinct labels. Confirmation names the target and hides manifest paths. |
| 6 | Watch party | Closing an unanswered prompt releases host controls. |
| 7 | Second subtitles | Unsupported embedded tracks are excluded. A failed selection reports the problem. |
| 8 | Profile | The profile menu has its own accessible name and contains Settings. |
| 9 | Details | Keyboard users can reach revealed actions and return to More. |
| 10 | First playback | Setup explains the need for an add-on and returns focus to Play on cancellation. |
| 11 | Settings | Jumping to a group focuses a field. Narrowing the window keeps that group visible. Clearing a search restores the previous group. Windows and update links preserve the draft, query and focus on return. |
| 12 | Seek | Automation exposes seconds and a formatted elapsed and total time. |
| 13 | Color | Accent, selection, secondary and muted labels meet 4.5∶1 in every palette. |
| 14 | Sign-in | Cancel appears while restoring a saved session. Cancelling returns to the email and password form with Retry available. |
| 15 | Validation | A rejected PIN, invalid port or invalid file index leaves the form open with the draft intact. |
| 16 | Search scope | Local results include loaded tracking and folder items. Provider status is separate. |
| 17 | Library | An empty filtered view offers a way to show all saved titles. |
| 18 | Unsupported media | The correct saved item opens and can be removed without playback. |
| 19 | Episodes | Changing season does not jump to the previous season’s episode number. |
| 20 | Servers | Retry repeats the failed operation and respects the current folder. |
| 21 | Downloads | A playlist is marked for streaming only. A successful queue action offers a link to Downloads. |
| 22 | Player errors | Recovery actions replace inactive transport controls. |
| 23 | Compact Home | Previous and Next work with animations disabled. |
| 24 | Language | Search, preference, subtitle timing, party and server controls have translated labels. |
| 25 | Local Home | A single local video has a compact play or resume action even without artwork. |
| 26 | Secondary pages | Page headings stay legible at narrow widths, with commands reachable and profile colors applied. |
| 27 | Tracking | Selection follows the same item or a nearby surviving row after refresh. |
| 28 | Updates | Skip this version names the effect. Manual checks can still retrieve the skipped release. |

The `--check-routes` fixture covers Back, focus, add-on confirmation, outside clicks and palette contrast. The [motion and navigation checks](motion.md) exercise compact layouts, filters, Settings, PIN entry and player actions. Use `--check-updates` and `--check-updates-rtl` for a synthetic release and `--check-dialog-layout` for the rendering matrix below.

### Verification

The [design system gallery](design-system.md) checks the geometry and separation of split controls, switching between Featured and Playback, live palette changes, pointer and pressed states, pure black, simulated Windows contrast colors, validation and compact layout. The English gallery references use 150% display scaling.

Run `./tools/Show-DesignSystem.ps1 -Screens` to capture production views at 1200 × 780 and 420 × 700 effective pixels without shell chrome. At the reference text size, the compact sign-in form must fit including the local storage note, password reveal and server picker. Guest Home must keep both actions in view. Check the section icons against the Settings labels and confirm that active Library filters remain visible when the toolbar collapses.

The [screen checks](../tests/PlayerControls.Native/DesignScreens.cs) also exercise the [artwork gradients](design-system.md#artwork-gradients). Compare the two featured titles at desktop width. Verify that rapid paging settles on the selected picture, a covered page defers sampling and a missing image clears the tint. Reduced motion should leave the gradient still. Simulated contrast colors should hide it.

The split controls pass covered 92 gallery checks and 135 dialog layouts across English, Arabic and German. The player and navigation checks ran in English and Arabic. The motion checks also exercise replacing a Discover query, scrolling through its results and loading another page when the first one is too short to scroll.

The [earlier Windows design regression checks](windows-design-verification.md) recorded 1,147 passing Release tests. The native host passed 458 interaction and appearance checks, including English and Arabic navigation, Settings, player and update flows. Its layout matrix passed 180 cases across 30 languages for update preferences, a synthetic release and Windows settings. The outside-click check uses WinUI hit testing on the margin and invokes the corresponding button through UI Automation. The test host uses simulated data for accounts, services and playback.

## Earlier visual baseline at `41a72ac`

| Element | Result in [Theme.xaml](../src/Nuvio.Desktop/Theme.xaml) |
| --- | --- |
| Updates and Windows settings | The dialogs share a 28-unit radius, 24-unit cards and a 16-unit radius on regular commands. A 56-unit minimum allows longer commands to wrap. |
| Type | The three bundled JetBrains Sans weights remain available. The desktop scale of 1.08 gives a 34.56 heading, 15.12 control text and 16.2 command text in effective pixels. WinUI handles monitor scaling. |
| Actions | The primary and secondary footer buttons are both 42 units high with a radius of 21. They measured 63 physical pixels at 150%. The primary action uses the profile accent. |
| Color | The baseline used `#0D0D0F` for the surface and `#F5F5F5` for the initial accent. [Dark theme overrides](../src/Nuvio.Desktop/Home/ProfileDialogLayout.cs) leave the Windows high contrast dictionary alone. |
| Status | The update dialog hides the empty status row. A failed check inserts a translated message above the footer and exposes it to assistive technology. |

## Evidence

| Check | Observation |
| --- | --- |
| Published x64 client | The sign-in and empty Guest Home PNGs at 1920 × 1230 matched the preceding WinUI preview byte for byte. UI Automation focused the release channel, then the retry action after a failed request. Compare the [previous dialog](reference/stage6/updates-previous-en.png) with the [current dialog](reference/stage6/updates-compact-en.png) at 640 × 904. The [offline state](reference/stage6/updates-offline-en.png) used a 900 × 1000 window. |
| Native dialogs | The test host rendered update preferences, a synthetic offer and Windows settings in all [30 UI languages](localization.md) at 620 × 850 and 1540 × 1220 client pixels. Across 180 layouts, WinUI reported no trimmed text. Reading direction, footer count and height passed. All 60 scrollable layouts reached the bottom and returned to the top. No dialog needed horizontal scrolling. See [Arabic settings](reference/stage6/updates-ar.png), [Tamil offer](reference/stage6/release-ta.png) and [German footer](reference/stage6/windows-de.png). Long content scrolls above the footer. The English release notes are fixture data. |
| Player | The native host captured transport, secondary subtitles, appearance and video settings in English, German, Tamil and Arabic at 640 × 800 and 1240 × 800. The [Arabic secondary track](reference/stage6/secondary-ar.png) shows a negative offset with the sign on the left. The clock and transport retain their order. These 32 images used simulated media. |
| Profiles | Keyboard checks followed a locked profile through PIN entry and Back. The PIN clears and focus returns to the same profile after a row change. In the Arabic, German and Greek comparison the PIN screens stayed unchanged. The German remember-profile label changed. Populated Home still needs a comparison with fixed shelf content. |

The published client used an isolated Guest profile and an unavailable update feed. The test host used synthetic preferences and release data. The host images capture the dialog layer without the client title bar. Windows tray and shortcut writes are disabled in those settings captures.

## Repeat the dialog checks

Run in a dedicated Windows desktop session. The [opt-in target](../tests/PlayerControls.Native/Controls.targets) replaces the entry point only in this build. The [layout check](../tests/PlayerControls.Native/DialogLayout.Checks.cs) runs against production XAML. Each process uses one exact [resource tag](../src/Nuvio.Domain/Localization/UiLocale.cs).

```powershell
$target = (Resolve-Path tests/PlayerControls.Native/Controls.targets).Path
$build = "artifacts/native-player-checks-local"
dotnet build src/Nuvio.Desktop -c Release --artifacts-path $build -p:RestoreLockedMode=true -p:CustomAfterMicrosoftCommonTargets="$target"
if ($LASTEXITCODE) { throw "Native host build failed" }
$bin = "$build/bin/Nuvio.Desktop/release_win-x64"
$locales = "en ar bg bn cs de el es fr he hr hu id it ja nb nl pl pt pt-BR ro ru sk ta tr uk ur vi zh zh-Hant".Split(" ")
foreach ($locale in $locales) {
    $run = Start-Process -FilePath "$bin/Nuvio.Desktop.exe" -WindowStyle Hidden -Wait -PassThru -ArgumentList "--check-dialog-layout", $locale
    Get-Content "$bin/dialogs/$locale/player-checks.txt"
    if ($run.ExitCode) { throw "Dialog check failed for $locale" }
}
```

Each locale runs at 360 × 430, 420 × 560 and 1268 × 814 effective pixels. The host checks empty and populated Collections, Add-ons, Plugins, updates, a synthetic release, server connection, profile editing, watch party, and five common prompts. Use the navigation checks for the six-page Settings editor, including the inline Windows and Updates controls and the unsaved-changes prompt.

Review the card PNGs and `player-checks.txt` under `dialogs/<locale>` beside the test executable. The host saves an extra `-end.png` when the tested scroll viewer overflows vertically. A successful trimming check alone cannot detect a covered control, a poor translation or an incorrect glyph. Inspect long labels, focus outlines, directional signs, scroll limits and the footer. Recheck at 100% and 200%, across monitors, with high contrast and with a live screen reader before signing off the [release checklist](rewrite-checklist.md).
