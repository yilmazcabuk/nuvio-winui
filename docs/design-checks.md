# WinUI design checks

For the current resources, component examples and gallery, see the [WinUI design system](design-system.md). Run `./tools/Show-DesignSystem.ps1 -Check` to verify the gallery and capture a fresh reference image.

## Current interaction checks

The production [dialog helper](../src/Nuvio.Desktop/DialogPresentation.cs) keeps the card below the measured title bar. In Settings, **Save** commits the profile draft. **Cancel**, Escape and clicking outside discard it. Escape in a populated search field clears the query first. Canceling an import or reset preview restores the previous draft. Only **Apply import** or **Apply defaults** commits the preview. With unsaved edits, choosing Sync now, sign out or add-ons prompts you to save, discard or return to editing.

The [profile palette](../src/Nuvio.Desktop/Settings/ProfileAppearance.cs) uses a default surface of `#0C0D11`, an elevated surface of `#1A1B20`, a card color of `#26282F` and an accent of `#FFFFFF`. Pure black is still optional. Across the twelve palettes the lowest solid-color contrast is 7.27∶1 for text on accents and 6.91∶1 for muted text on the three base surfaces. These figures exclude imagery and transparency.

Live services, system high contrast, text scaling and screen-reader output need separate visual and accessibility passes.

| # | Area | Expected behavior |
| --- | --- | --- |
| 1 | Collections | Save and Enter commit a typed collection or folder once. |
| 2 | Search | Filters scroll out of the way and the first poster is reachable at 541 × 339. |
| 3 | Back | Returning from a player or child page preserves the parent location, selection and focus. A direct local resume returns to Home. |
| 4 | Defaults | Cancelling a reset keeps the prior preferences. Only Apply defaults accepts the preview. |
| 5 | Add-ons | Configurations on one host have distinct labels. Confirmation names the target and hides manifest paths. |
| 6 | Watch party | Closing an unanswered prompt releases host controls. |
| 7 | Second subtitles | Unsupported embedded tracks are excluded. A failed selection reports the problem. |
| 8 | Profile | The profile menu has its own accessible name. Show Settings once, using the profile menu only when the navigation has no Settings command. Opening Settings keeps the profile button in place. |
| 9 | Details | Keyboard users can reach revealed actions and return to More. |
| 10 | First playback | Setup explains the need for an add-on and returns focus to Play on cancellation. |
| 11 | Settings | Jumping to a group focuses a field. Narrowing the window keeps that group visible. Clearing a search restores the previous group. Windows and Updates expand in place under On this PC. A search reveals the matching control. Switching groups preserves the draft until Save or Cancel. |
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
| 28 | Updates | Skipping a version in Settings takes effect on Save. Skipping from the update banner takes effect immediately. Manual checks can still retrieve the skipped release. |

The `--check-routes` fixture covers Back, focus, add-on confirmation, outside clicks and palette contrast. The [motion and navigation checks](motion.md) exercise compact layouts, filters, Settings, PIN entry and player actions. Use `--check-updates` and `--check-updates-rtl` for a synthetic release and `--check-dialog-layout` for the rendering matrix below.

### Verification

The [design system gallery](design-system.md) checks the geometry and separation of split controls, switching between Featured and Playback, live palette changes, pointer and pressed states, pure black, simulated Windows contrast colors, validation and compact layout. The English gallery references use 150% display scaling.

Run `./tools/Show-DesignSystem.ps1 -Screens` to capture production views at 1200 × 780 and 420 × 700 effective pixels without shell chrome. At the reference text size, the compact sign-in form must fit including the local storage note, password reveal and server picker. Guest Home must keep both actions in view. Check the section icons against the Settings labels and confirm that active Library filters remain visible when the toolbar collapses.

The [screen checks](../tests/PlayerControls.Native/DesignScreens.cs) also exercise the [artwork gradients](design-system.md#artwork-gradients). Compare the two featured titles at desktop width. Verify that rapid paging settles on the selected picture, a covered page defers sampling and a missing image clears the tint. Reduced motion should leave the gradient still. Simulated contrast colors should hide it.

### Ambient mode

1. In **Settings → Appearance**, check that a new profile starts at 74% with all areas enabled. Preview 0% and 100%, cancel, then reopen. Save a different intensity and verify that it survives a restart and stays separate from another profile.
2. Disable one area at a time. Change the featured title, open Details and Streams, then move between posters in Discover and Library with the pointer and keyboard. Check that only enabled areas respond. Switch profiles and sign out to check the return to default lighting.
3. In the [published player](player-controls.md#check-the-published-player), try a wide video and a portrait clip. Resize through a matching aspect ratio. Check that only unused margins light up, captions stay readable and a session override in **Video settings** leaves the saved profile unchanged.
4. Turn off **Gentle motion** and repeat with system animation effects disabled. The artwork lighting should remain still. Enable a Windows contrast theme and check that the glow disappears, including in the player and settings preview.

### Native checks

Build the test host using the commands below. Pass one option at a time to the test executable. Save each report before running the next check.

| Area | Options |
| --- | --- |
| Settings, search and navigation | `--check-navigation`, `--check-navigation-rtl` |
| Back, focus and session recovery | `--check-routes`, `--check-profile-restore` |
| Desktop and motion | `--check-windows-shell`, `--check-motion` |
| Player | `--check-player-controls`, `--check-player-controls-rtl` |
| Update scenarios | `--check-updates`, `--check-updates-rtl` |
| Gallery and production views | `--check-design-system`, `--capture-design-screens` |
| Dialogs in a single language | `--check-dialog-layout en` |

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

Review the card PNGs and `player-checks.txt` under `dialogs/<locale>` beside the test executable. The host saves an extra `-end.png` when the tested scroll viewer overflows vertically. A successful trimming check alone cannot detect a covered control, a poor translation or an incorrect glyph. Inspect long labels, focus outlines, directional signs, scroll limits and the footer. Recheck at 100% and 200%, across monitors, with high contrast and with a live screen reader before signing off the [release checklist](roadmap.md).
