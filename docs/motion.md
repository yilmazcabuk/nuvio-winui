# Desktop motion

[DesktopMotion](../src/Nuvio.Desktop/DesktopMotion.cs) uses the Kotlin desktop [motion timings](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/Tokens.kt) and [group reveal](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/WindowsMotion.kt). The standard easing curve is cubic Bézier (0.2, 0, 0, 1). A reveal runs on the incoming group so keyboard focus and the scroll position stay with the same controls.

| Area | What to check |
| --- | --- |
| Launch and profiles | Normal launch plays the original 72 frames at 60 fps. Click or press a key to skip. Sign-in enters at 94% scale. Profiles enter 80 ms apart. Resizing should keep existing cards visible. |
| Navigation | Changing tabs moves the selection marker along the row or sidebar in 150 ms and reveals content from 5 effective pixels below. Resizing places the marker immediately. The first 60 effective pixels of Home scrolling fade the header from artwork to the page surface. |
| Home | Page forward, wrap and reverse. Text travels 18% of the viewport width and artwork travels 5.5%. The active dot grows from 8 to 32. Only the incoming artwork waits for decoding. |
| Posters and playback progress | Hover over a poster or its caption. The artwork zooms to 102.5% in 110 ms inside the rounded tile. The caption and badges stay still. Reduced motion uses a subtle tint. Return from Details with a mouse and check that the card has no outline. Use the arrow keys and check that the system focus indicator fits the artwork. A returning video interpolates only the change in progress over 220 ms. Drag the resume prompt partway and release to return it to rest. |
| Search and downloads | Changing filters, results or download status reveals the group. Appending another provider batch or updating a byte count should keep it steady. |
| Details and sources | Check that a loaded title logo replaces the text without moving the actions. Missing artwork and contrast themes keep the text visible. Expand and collapse the synopsis and check that the library, watched and history buttons remain accessible. Changing seasons reveals the new list. Opening and returning from streams uses a 160 ms fade. |
| Calendar | Only dates travel 12 effective pixels in the direction of the incoming month over 220 ms. The weekday labels stay fixed. Selecting a day preserves the other buttons and artwork. |
| Player | The [player controls](../src/Nuvio.Desktop/Player/PlayerView.Motion.cs) use desktop player timings for controls, scrubbing, skip, pause, messages and menus. With reduced motion the pause and skip deadlines stay the same. |

The WinUI pager uses a 400 ms settle for button and timer changes. The Kotlin pager uses scroll physics. The original splash is a pre-rendered transparent atlas, independent of the installed shortcut icon. [RenderMark.cjs](../src/Nuvio.Desktop/Launch/RenderMark.cjs) documents regeneration from the sibling Kotlin checkout. The app has no JavaScript or Skia runtime dependency for this effect.

## Run the checks

Build the [native test host](player-controls.md) and pass `--check-motion` to its executable. This exercises the production WinUI views with an isolated profile, local images, synthetic titles, stream choices, download rows and calendar dates. The host also accepts `--check-navigation`, `--check-navigation-rtl`, `--check-profile-restore`, `--check-player-controls` and `--check-player-controls-rtl`. Read `player-checks.txt` after each run. These checks cover view state and interaction. Comparing individual frames, frame pacing and mixed-DPI transitions requires a separate visual pass.
