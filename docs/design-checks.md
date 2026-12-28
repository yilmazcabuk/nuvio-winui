# WinUI design checks

The Windows 11 pass used the app at `41a72ac` and 150% display scaling. The [roadmap](roadmap.md#visual-acceptance) links the pinned desktop tokens, type scale and motion rules. The [reference gallery](reference/README.md) keeps earlier side-by-side comparisons. This pass covers specific screens and states. The full visual matrix remains open.

## What changed

| Element | Result in [Theme.xaml](../src/Nuvio.Desktop/Theme.xaml) |
| --- | --- |
| Updates and Windows settings | The dialogs share a 28-unit radius, 24-unit cards and a 16-unit radius on regular commands. A 56-unit minimum allows longer commands to wrap. |
| Type | The three bundled JetBrains Sans weights remain available. The desktop scale of 1.08 gives a 34.56 heading, 15.12 control text and 16.2 command text in effective pixels. WinUI handles monitor scaling. |
| Actions | The primary and secondary footer buttons are both 42 units high with a radius of 21. They measured 63 physical pixels at 150%. The primary action uses the profile accent. |
| Color | The default surface is `#0D0D0F`. Checked boxes and selection markers use the profile accent, initially `#F5F5F5`. [Dark theme overrides](../src/Nuvio.Desktop/Home/ProfileDialogLayout.cs) leave the Windows high contrast dictionary alone. |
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
    Get-Content "$bin/player-checks.txt"
    if ($run.ExitCode) { throw "Dialog check failed for $locale" }
}
```

Review the PNGs under `dialogs/<locale>` beside the test executable. The host saves an extra `-end.png` whenever the body scrolls. A successful trimming check alone cannot detect a covered control, a poor translation or an incorrect glyph. Inspect long labels, focus outlines, directional signs, scroll limits and the footer. Recheck at 100% and 200%, across monitors, with high contrast and with a live screen reader before signing off the [release checklist](rewrite-checklist.md).
