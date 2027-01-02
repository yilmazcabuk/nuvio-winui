# Desktop motion

[DesktopMotion](../src/Nuvio.Desktop/DesktopMotion.cs) adapts the Kotlin desktop [timings](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Tokens.kt) and [group reveal](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/WindowsMotion.kt). Lay out the final state first. Most fades take 150 ms, movement takes 220 ms and large artwork crossfades take 400 ms. The standard easing curve is cubic Bézier (0.2, 0, 0, 1). Distances below are in effective pixels.

| Area | What to check |
| --- | --- |
| Launch and profiles | Click or press a key to skip the 72-frame, 60 fps splash. Wide sign-in artwork fades in while the form stays still. Profile contents rise 6 pixels with 24 ms between starts, capped at 96 ms. Resize without replaying the entrance. Open a locked profile and check PIN focus. |
| Liquid Glass | Move a mouse or pen across the navigation, featured actions, pager, grouped Details actions and player controls. A [reflection](../src/Nuvio.Desktop/Design/GlassLight.cs) follows the pointer inside each rounded group and brightens on press. Touch gives one pulse. Check that the light clears on exit. |
| Navigation | Switch from Home to Library and reverse before the pill arrives. Only the background stretches. It moves from its current position in 190 ms and settles by 270 ms. Check that Discover remains legible as the highlight passes. Page content rises 5 pixels. Change between row and sidebar layouts and check immediate alignment. |
| Featured Home | Page forward, wrap and reverse. Text moves 14 pixels, artwork travels at most 28 and the actions stay still. Only the incoming picture waits for decoding. The active dot grows from 8 to 32 in 220 ms. |
| Scrolling | Scroll down Home. The top bar fades to the page surface over one header height. Only the backdrop lags behind the feed, by at most 60 pixels. Reduced motion keeps it aligned with the text. |
| Posters and progress | Hover over artwork or its caption. Only the image zooms to 102.5% in 110 ms. Touch should leave no zoom behind. Return from Details and check keyboard focus. Only a changed checkpoint for the same video animates. Drag the resume prompt partway and release to return it to rest. |
| Search, downloads and Settings | Filters, empty results and changed download status can fade in. Keep populated results steady while typing, appending batches or updating byte counts. Switch Settings sections and expand Windows or Updates. Only the new body fades in. |
| Details and sources | Wait for a decoded logo before the title crossfade. Missing artwork and contrast themes keep the text visible. Reverse a synopsis change and toggle Save, watched or history. Only changed icons animate. Check that Undo remains usable. Streams opens and closes with a 160 ms fade. Filtering should keep the list steady. |
| Calendar | Use arrow keys to cross a month boundary. Dates enter from 12 pixels to the right for the next month and the left for the previous month. Directions reverse in right-to-left layouts. Weekday labels stay fixed. The agenda changes only when a date is selected. |
| Player | Open [player menus](../src/Nuvio.Desktop/Player/PlayerView.Motion.cs). Panels enter 14 pixels from below or from the trailing edge for subtitles. Open Timing and go back. Only the page moves, reversing direction on Back. Scrub to replace preview frames without repeated fades. |

The original splash uses a pre-rendered transparent atlas independent of the installed shortcut icon. [RenderMark.cjs](../src/Nuvio.Desktop/Launch/RenderMark.cjs) documents regeneration from the sibling Kotlin checkout. Playback needs no JavaScript or Skia runtime.

## Interrupt a transition

Turn off Windows animation effects during a tab change or while a player panel opens. Repeat with a Windows contrast theme. Check that the selected state appears immediately and keyboard focus still works. Save **Settings → On this PC → Windows → Reduce motion** and relaunch. The splash, automatic featured rotation and hover previews should stay off. Button presses retain a tint without scaling.

With motion restored, turn off Windows transparency effects and check that new glass reflections stay off. Try the player's own reduced motion option and switch away from an open player window. The panel should remain usable on return. Pause and skip deadlines stay the same.

## Run the checks

Build the [native test host](player-controls.md) and pass `--check-motion` to its executable. It uses an isolated profile, local images, synthetic titles, stream choices, download rows and calendar dates. Run `--check-design-system` for button states and `--check-profile-restore` for startup. Exercise both reading directions with `--check-navigation`, `--check-navigation-rtl`, `--check-player-controls` and `--check-player-controls-rtl`. Read `player-checks.txt` after each run. Inspect frame pacing, touch and mixed-DPI transitions separately on a device.
