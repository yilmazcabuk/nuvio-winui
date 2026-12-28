# Windows visual references

See the [Liquid Glass gallery](../design-system.md) for the current native desktop and compact screenshots. The comparisons below document earlier versions.

## Settings and playback

The [WinUI design checks](../design-checks.md) compare the compact update dialog before and after applying the shared theme. They also cover Windows options, long translations, right-to-left captions and the offline state.

## Comparison at 150% scale

The [Stage 4 evidence](../stage4.md) pairs [original browsing controls](kotlin-stage4/) with [WinUI screenshots](stage4/) for catalogs, Details, providers, downloads and parties. See [comparison limits](../stage4.md#visual-checks-and-operating-limits) for the original guest-only views and WinUI dialog differences.

[Packaged Kotlin components](kotlin-stage3.md) provide the reference for profiles, playback languages and Continue Watching. The [size checks](profile-sizes.md) cover 100%, 150% and 200% XAML scales. These compare individual controls and layouts. The complete window still differs in navigation, chrome and dialog presentation.

| Screen | Kotlin | WinUI 3 |
| --- | --- | --- |
| Sign-in | [Original](sign-in.png) | [Preview](winui/sign-in.png) |
| Choose a profile | [Original](kotlin-stage3/picker.png) | [Preview](winui/picker.png) |
| Manage Profiles | [Original](kotlin-stage3/profiles.png) | [Preview](winui/profiles.png) |
| Edit profile | [Original](kotlin-stage3/profile-editor.png) | [Preview](winui/profile-editor.png) |
| Guest Home | [Original](home.png) | [Preview](winui/home.png) |
| Continue Watching | [All three styles](kotlin-stage3/continue-watching.png) | [Card](winui/continue-watching.png) · [Wide](winui/continue-wide.png) · [Poster](winui/continue-poster.png) |
| Continue Watching settings | [Layout picker](kotlin-stage3/continue-preferences.png) · [Episode options](kotlin-stage3/continue-options.png) | [Layout picker](winui/continue-preferences.png) · [Episode options](winui/continue-options.png) |
| Interrupted playback | [Original](kotlin-stage3/resume-prompt.png) | [Resume prompt](winui/resume-prompt.png) |
| Catalog details | [Original](kotlin-stage4/details.png) | [Same title](stage4/movie.png) · [Offline fixture](winui/catalog-details.png) |
| Movie marked watched | Capture pending | [Preview](winui/movie-actions.png) |
| Guest settings | Capture pending | [Preview](winui/settings.png) |
| Playback languages | [Audio](kotlin-stage3/audio.png) · [Subtitles](kotlin-stage3/subtitles.png) | [Preferred and secondary languages](winui/playback-languages.png) |
| Movie streams | [Original](kotlin-stage4/streams.png) | [Same title](stage4/streams.png) · [Offline fixture](winui/streams.png) |

The WinUI captures use a 1920 × 1230 window including the system frame. Start the [published client](../../README.md#try-the-preview) with no arguments for sign-in. Use the offline catalog for Home and select **View Details** for the first title. Capture Home before the carousel advances at eight seconds.

The picker captures at `a27dec9` and profile editor at `9c0d468` use a synthetic account with Alex (green, no PIN) and River (purple, PIN enabled). Choose **Manage Profiles**, then Alex. The fixture has empty artwork catalogs, so the picker uses initials and the editor disables the background list. The [original picker](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/profiles/ProfileSelectionScreen.kt#L391-L497) places a 34-unit pencil badge at the lower right in edit mode. The 30-unit lock appears only in selection mode. WinUI uses native focus indicators, controls and icon glyphs. The heading, initials, name labels and edit badges line up within two physical pixels at this size. The [Kotlin capture](kotlin-stage3/profiles.png) omits the launch backdrop. WinUI retains the backdrop and Sign Out button. The editor still uses a WinUI dialog.

The Details and Streams captures show the same **The Last Eclipse** fixture in the self-contained x64 preview. The Details captures at `13c4de0` show the initial keyboard focus and the result of **More actions → Mark as watched**.

The [Settings capture](winui/settings.png) at `30a015e` uses the offline guest catalog with rotation off and recent searches enabled. Choose **Arctic Blue** and **Pure black background**, then select **Done**. Reopen Settings. The guest picker offers all 12 themes. Scroll past Library to see recent searches, preferred audio and subtitle languages and the preference transfer controls.

For the [playback languages capture](winui/playback-languages.png) at `30a015e`, use the offline catalog with the default theme. Set audio to **Czech** with **English** as the secondary choice. Set subtitles to **Chinese (Traditional)** with **Dutch** as the secondary choice. Choose **Done**, reopen Settings and scroll until **Playback** is at the top. The four choices should remain visible above **Profile preferences**.

The [Card capture](winui/continue-watching.png) at `30a015e` uses four synthetic movie checkpoints. The landscape cards follow the pinned [Kotlin component](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/home/components/HomeContinueWatchingSection.kt#L683-L889). Each measures 346 × 195 logical pixels at the reference size, with a 12-unit corner radius, 18-unit gap and a 3-unit progress line.

The [Wide](winui/continue-wide.png), [Poster](winui/continue-poster.png) and [picker](winui/continue-preferences.png) captures at `30a015e` use the same checkpoints. At this size, Wide uses 350 × 140 cards with a 90-unit artwork strip. Poster uses a 176 × 261 artwork area. The [original responsive layout](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/home/components/HomeContinueWatchingSection.kt#L1263-L1337) changes Wide at 768, 1024 and 1440 logical pixels. The [packaged component](kotlin-stage3/continue-watching.png) confirms centered crops, the Wide percentage below the bar and a single title on movie posters.

### Reproduce the Continue Watching fixture

After publishing, use PowerShell 7 from the repository root. This seeds a fresh catalog sandbox. Scroll Home to 52% while **The Last Eclipse** is featured. The four landscape badges should read **1h 10m left**, **41m left**, **1h 26m left** and **48m left**. Choose **Settings → Continue Watching → Wide** or **Poster**, then **Done**. Check that all four titles keep their order and progress. For the settings capture choose **Poster**, **Separate Upcoming Row** and **Details for Upcoming Only**. Scroll until the Continue Watching heading sits just below Settings.

```powershell
$catalog = (Resolve-Path tests/VisualFixtures).Path
$previous = $env:NUVIO_TEST_PROFILE
try {
    $env:NUVIO_TEST_PROFILE = [guid]::NewGuid().ToString('N')
    $profileRoot = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "Nuvio.WinUI/Preview/Sandboxes/$env:NUVIO_TEST_PROFILE"
    foreach ($part in 'Catalog', 'Guest', $catalog) {
        $key = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($part))
        $profileRoot = Join-Path $profileRoot ([Convert]::ToHexString($key))
    }
    New-Item -ItemType Directory -Path $profileRoot -ErrorAction Stop | Out-Null
    $items = Get-Content "$catalog/films.json" -Raw | ConvertFrom-Json
    $rows = 0..3 | ForEach-Object {
        $item = $items.metas[$_]
        @{
            Session = @{ ProfileId = 1; ParentMetaId = $item.id; VideoId = $item.id; Title = $item.name; IsCatalog = $true }
            ProgressKey = $item.id
            LastPositionMs = @(1480000, 3230000, 501000, 2780000)[$_]
            DurationMs = 5700000
            LastUpdatedEpochMs = 1800000000000 - $_
            IsCompleted = $false
        }
    }
    ConvertTo-Json -InputObject $rows -Depth 7 | Set-Content "$profileRoot/playback-1.json"
    # Optional. Remove the next two lines to skip the one-time launch prompt.
    $target = @{ ContentId = $items.metas[0].id; Season = $null; Episode = $null }
    @{ ProfileId = 1; IsCatalog = $true; Identity = $target } | ConvertTo-Json -Depth 6 -AsArray | Set-Content "$profileRoot/resume-1.json"
    & ./artifacts/win-x64/Nuvio.Desktop.exe --catalog $catalog
} finally {
    $env:NUVIO_TEST_PROFILE = $previous
}
```

The [resume prompt](winui/resume-prompt.png) at `30a015e` appears before scrolling and expires after 15 seconds. It uses a 54 × 78 cover, a 42-unit play button and a 72-unit bottom margin. For the [episode options](winui/continue-options.png) capture, keep Card selected. Choose **Separate Upcoming Row**, **Details for Upcoming Only** and **Blur unwatched episodes**. Scroll Settings to show the row above **Library**. No account or network access is required.

The stream capture reflects `1d7974e`. Select **Play** in Details and connect a loopback add-on that returns two movie sources for `movie-0`. The sample labels are **Test Cinema** (1080p · English) and **Backup** (720p · English). They are synthetic and make no claims about decoded resolution.

The wide stream chooser follows the original [panel geometry](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/streams/StreamsTabletLayout.kt#L181-L230) and [card spacing](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/streams/StreamCard.kt#L87-L141). WinUI draws the translucent panel with in-app acrylic and a dark fallback. The Stage 4 comparison uses Wild Mountain. The right-hand panel retains stacked choices. WinUI includes download and autoplay actions. Blur and focus transitions still need motion comparisons.

The Kotlin Home reference includes a version-specific update notice 102 pixels tall. WinUI leaves this out. Compare the title, metadata, two-line synopsis, action and shelf relative to the content area. The extra vertical space changes the backdrop crop. The native title bar, focus outlines, icon shapes and text rasterization also differ. This pair of full-window images covers one display scale and window size.

## Kotlin reference setup

The [sign-in screen](sign-in.png) uses a fresh data folder. [Home](home.png) uses one local guest, ten invented titles in two loopback catalogs and five backgrounds from the API repository. Neither capture uses a signed-in account.

| Source | Revision |
| --- | --- |
| nuvio-desktop | `ad7db437e6bbc6d7416398f92fd6b36b89af4b23` |
| nuvio-core | `8bcee0ebf853a96df26ca6d71bb57fb09e8ef782` |
| nuvio-api | `1d6b9d1f94fb75a673167765e3caf52d2ce46edd` |

The capture used the existing x64 release app image in `composeApp/build/compose/binaries/main-release/app/Nuvio`. The matching local release artifact is `Nuvio-Windows-x64-0.1.44-beta.msi` (MSI version 1.1.44), SHA-256 `989D797DCEFA76A451BEE5B74E93022DF531EA5BA70C237EA2206475C9E9E9B4`. Keep this binary outside the repository.

## Reproduce

Use an interactive Windows session with the primary display at 150% and PowerShell 7.4 or newer. Place the old desktop release tree alongside this repository. The optional guest run needs Python 3 and the sibling API checkout for artwork. Run from this repository's root.

```powershell
./docs/reference/Capture-Desktop.ps1 -DesktopRoot ../nuvio-desktop
./docs/reference/Capture-Desktop.ps1 -DesktopRoot ../nuvio-desktop -GuestHome
```

Each run gives the launched process fresh app data, cache, WebView2 and Java home paths under the desktop checkout's ignored `build/winui-reference` directory. The script captures only the launched window after 8 and 15 seconds. Leave the window untouched and move the pointer outside it. Screenshots include the system frame. Only the guest catalog server runs locally. The old app may independently check for updates.

At 1280 × 820 logical units the window measured 1920 × 1230 pixels at 144 DPI. The empty form matched byte for byte across two launches at 15 seconds. Compare Home visually because the carousel advances and the update banner depends on available releases. These captures cover one display scale. They do not verify playback, saved sessions, motion or other window sizes.
