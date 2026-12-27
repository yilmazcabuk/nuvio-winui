# Packaged Kotlin controls at 150% scale

These nine images show the original Kotlin components with the synthetic profiles, artwork and language choices used for the [WinUI comparisons](README.md). The test host supplied the data and placed the components on a plain background. Compare controls within each view. The title bar, navigation, page background and full Home layout differ.

| Kotlin component | WinUI comparison | What to check |
| --- | --- | --- |
| [Picker](kotlin-stage3/picker.png) · [Manage Profiles](kotlin-stage3/profiles.png) | [Manage Profiles](winui/profiles.png) | River has a lock in selection mode. Both initials get pencil badges when editing. The Kotlin heading stays “Who's watching?” |
| [Edit Profile](kotlin-stage3/profile-editor.png) | [Manage Alex](winui/profile-editor.png) | The empty catalog shows Alex’s initial and the Normal background. Kotlin displays a full page with “Loading avatars…” while WinUI uses a dialog. |
| [Three Continue Watching rows](kotlin-stage3/continue-watching.png) | [Card](winui/continue-watching.png) · [Wide](winui/continue-wide.png) · [Poster](winui/continue-poster.png) | Card shows time left. Wide puts percentage watched under the line. Poster shows a movie title without a type label. |
| [Resume prompt](kotlin-stage3/resume-prompt.png) | [Interrupted playback](winui/resume-prompt.png) | Check the lower margin, cover, title, Movie subtitle, play button and progress line. |
| [Poster selected](kotlin-stage3/continue-preferences.png) · [Episode options](kotlin-stage3/continue-options.png) | [Layout selector](winui/continue-preferences.png) · [Episode options](winui/continue-options.png) | The Kotlin Poster page explains that episode thumbnails apply only to the calendar. The Card example enables thumbnail blur. |
| [Audio](kotlin-stage3/audio.png) · [Subtitles](kotlin-stage3/subtitles.png) | [Playback](winui/playback-languages.png) | Audio shows Czech then English. Subtitles show Chinese (Traditional) then Dutch. WinUI groups all four choices together. |

## Capture method

Use the [0.1.44-beta release app image](README.md#kotlin-reference-setup) with the desktop JAR whose SHA-256 is `6870F6B2C923196F814D40ACCAB4767B067C58AEAC4648D6CA8BA5158B319AFB`. The temporary Compose host used Kotlin 2.4.10, its matching Compose compiler plugin and Temurin 25.0.5. Compile against the packaged JARs with the desktop JAR as a friend path for internal composables. Keep these tools outside the WinUI build.

The host ran on a private Windows desktop with software rendering, a fresh AppData directory, separate Java home and temporary paths, and a hosts file containing only localhost. It checked the resolved storage root before loading the guest. A loopback server supplied four local JPEGs and empty artwork catalogs. This avoided starting the old desktop launcher, update checks and account services.

Use an undecorated 1280 × 820 Compose window with the default White palette of `NuvioTheme` in dark mode. At 144 DPI the window measured 1920 × 1230 pixels. Capture the guest window with `PrintWindow` after checking both its process ID and desktop. The PNGs preserve the entire window.

- Load guest profiles Alex (slot 1, `#4DB788`) and River (slot 2, `#9A639A`, PIN enabled) without avatars. Open [ProfileSelectionScreen][picker], activate **Manage Profiles** inside that window and display [ProfileEditScreen][edit] for Alex.
- Supply the first four [fixture movies](../../tests/VisualFixtures/films.json) in file order with their images as both poster and backdrop. Use 5,700,000 ms durations and positions 1,480,000, 3,230,000, 501,000 and 2,780,000 ms. Stack three [HomeContinueWatchingSection][history] instances with Card, Wide and Poster styles. This shows three alternatives in one capture. A normal Home page selects one. The fourth landscape card extends past the right edge. The four Wide progress values round to 26%, 57%, 9% and 49%. Display [NuvioFloatingPrompt][prompt] at the bottom center for the first movie.
- Place the tablet page header and [Continue Watching settings][options] in a lazy column with 40 units of padding and 18 units between groups. Use **Separate Upcoming Row** and **Details for Upcoming Only**. For the upper view select Poster. For the lower view select Card, enable blur and start at list item 3. Render `PlaybackAudioSettings` and `PlaybackSubtitleSettings` with `cs`, `en`, `zh-tw` and `nl`.

The captures verify static rendering at one size. They do not measure transitions, focus traversal, player behavior, sign-in or restored settings. The [signed-in round trip](../cross-release.md) covers data exchange separately.

[picker]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/profiles/ProfileSelectionScreen.kt
[edit]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/profiles/ProfileEditScreen.kt
[history]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/home/components/HomeContinueWatchingSection.kt
[prompt]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/core/ui/FloatingPrompt.kt
[options]: https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/settings/ContinueWatchingSettingsPage.kt
