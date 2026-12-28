# Episode artwork and launch recovery

The published Windows x64 app at `142ff3b` loaded an HTTPS episode thumbnail on both a partial episode and its neighbor in Next Up. The blur and thumbnail switches changed both cards. Accepting the launch prompt selected the correct episode, including the released successor of a completed episode.

## Test setup

The Release files ran from a separate copy on a private Windows desktop. Each launch used an isolated synthetic guest workspace. The harness checked the desktop of the target window before using Windows UI Automation or capturing the app. It used a loopback catalog with two fictional series and two episodes each. The catalog exposed a 150-second synthetic clip and the same [public libpng test image](https://raw.githubusercontent.com/pnggroup/libpng/libpng16/pngtest.png) for each episode. The image came over HTTPS through the normal [cover loader](../src/Nuvio.Windows/Artwork/CoverSource.cs). No trust settings changed.

Signal One had a 35-second checkpoint in S1 E1. Signal Two had completed S1 E1 and had a released S1 E2. Neither title supplied fallback artwork. This isolated the episode image from the series poster.

## Artwork

The harness opened Settings, changed **Blur unwatched episodes** and **Prefer episode thumbnails**, chose **Done**, and checked each persisted value. It scrolled the Continue Watching row to the same position before capturing each state. Both cards showed the expected season, episode and title.

| Card layout state | S1 E1 in progress | S1 E2 Next Up |
| --- | ---: | ---: |
| Episode thumbnails enabled | 0.8180 | 0.8180 |
| Blur enabled | 0.1632 | 0.1632 |
| Episode thumbnails disabled | 0.0000 | 0.0000 |
| Thumbnails restored, blur disabled | 0.8180 | 0.8180 |

Each number is the mean absolute difference between horizontally adjacent RGB channel values on a 0–255 scale. The samples covered 370 × 90 pixels starting at (180, 690) and (726, 690) in 1920 × 1230 window captures. A visual check confirmed that the artwork softened with blur enabled. The values describe this image and layout only.

## Resume prompt

- Opening Settings dismissed the prompt and left Home usable. The next launch did not repeat it. A targeted synthetic Escape did not establish keyboard dismissal on the private desktop, so this check covers navigation away from the prompt.
- Accepting Signal Two opened the source picker for S1 E2. The provider received a fresh metadata request and a request for that episode’s streams.
- Accepting Signal One opened S1 E1. With HTTP byte ranges enabled, the clip resumed from 35 seconds. Pausing and closing the window saved 38 seconds and an identity-only launch hint.
- The next launch offered that hint. The prompt expired after the 15-second display interval. Disabling the preference suppressed a newly seeded hint. Re-enabling it did not resurrect the consumed hint.

The same clip on a server that ignored byte ranges exposed a recovery problem in `142ff3b`. It played from the beginning, then closing the window replaced 35 seconds with 2.5 seconds.

## Checkpoint fix

A clean Release publish at `920fb84` repeated the prompt journey on the same synthetic episode. Each run began with a 35-second checkpoint. [PlaybackCoordinator](../src/Nuvio.Application/Playback/PlaybackCoordinator.cs) now retains that position until playback reaches it or the player observes a deliberate seek.

| Server and action | Saved result after closing the window |
| --- | --- |
| HTTP 200 ignored the range. Playback reached 2.5 seconds. | 35 seconds. The entire history file matched its initial SHA-256. |
| HTTP 206 honored the range. Playback continued normally. | 38 seconds. |
| HTTP 206 honored the range. The viewer selected **Back 10 seconds**. | 30.75 seconds. |

The [stream playback tests](../tests/Nuvio.Tests/Player/StreamPlaybackJourneyTests.cs) reproduce both server responses with libmpv. The [coordinator tests](../tests/Nuvio.Tests/Playback/PlaybackCoordinatorTests.cs) also check that catching up after a failed resume makes progress writable again. A server without byte ranges can still start playback from the beginning.

## Public metadata and thumbnail checks

A separate temporary C# harness used the Release assemblies from `920fb84` with public catalog and episode metadata. It used no account, private library, cookies or playback requests. Images stayed in memory. The harness discarded each frame after checking that the Windows bitmap decoder returned a nonempty image with varying colors.

The [TVmaze public API](https://www.tvmaze.com/api) returned ten matches for [Planet Earth](https://api.tvmaze.com/search/shows?q=planet%20earth). The harness read that API’s JSON directly and passed the first episode’s medium image URL for each of two nature documentaries to the unmodified [Nuvio artwork loader](../src/Nuvio.Windows/Artwork/CoverSource.cs). Both direct HTTPS responses from `static.tvmaze.com` decoded successfully.

| TVmaze episode list | Episodes with images | S1 E1 response | Decoded frame |
| --- | ---: | ---: | --- |
| [Planet Earth](https://api.tvmaze.com/shows/768/episodes) | 11 of 11 | 6,154 bytes | 250 × 140, 140,000 BGRA bytes |
| [Planet Earth II](https://api.tvmaze.com/shows/22036/episodes) | 6 of 6 | 8,752 bytes | 250 × 140, 140,000 BGRA bytes |

The [Cinemeta manifest](https://v3-cinemeta.strem.io/manifest.json) loaded through [Nuvio’s add-on adapter](../src/Nuvio.Infrastructure/Streams/AddonStreamProvider.cs). Its top movie and series catalogs returned HTTP 307 to another host. Direct metadata requests for two public series IDs returned 32 entries for [Planet Earth](https://v3-cinemeta.strem.io/meta/series/tt0795176.json) and 27 for [Cosmos](https://v3-cinemeta.strem.io/meta/series/tt0081846.json). The S1 E1 images from `episodes.metahub.space` both returned HTTP 301. The app followed none of these redirects. A secondary public [TMDB add-on](https://github.com/mrcanelas/tmdb-addon) exposed a manifest, but catalog and metadata requests failed during the check.

These Stage 3 checks established direct HTTPS image decoding and exposed a compatibility limit for redirecting providers. TVmaze was a test data source only. The full WinUI card and prompt checks above used controlled metadata. Public service responses may change. Authentication, physical keyboard input and touch gestures remain unverified here.

## Stage 4 follow-up

At `600e503`, the Release adapter accepted one public hop from each Cinemeta top catalog to the matching path on `cinemeta-catalogs.strem.io`. The Windows image loader accepted the public Metahub redirect to `image.tmdb.org/t/p/`. A fresh, anonymous check retrieved 50 movies, 50 series and a 62,832-byte episode image. These observations depend on current public responses.

[Redirect fixtures](../tests/Nuvio.Tests/Catalog/RedirectTests.cs) cover the allowed paths and reject lookalike hosts, insecure destinations, embedded credentials, private prefixes and token-bearing URLs. Other redirect chains can still fail. This exception does not apply to authenticated server requests.

## Home and Search at `4c84306`

The self-contained x64 preview passed the publish verifier. The 1,097 automated tests passed with no skips. The following checks used isolated Guest data on a Windows 11 desktop at 150% scaling.

- **Public artwork.** A Metahub background returned HTTP 307 to the same public image path on `live.metahub.space`. Following that single hop returned an image and the banner rendered. The [redirect tests](../tests/Nuvio.Tests/Catalog/RedirectTests.cs) reject changed IDs, paths and origins. A second banner and three resume cards started with small poster URLs only. All four rendered the matching landscape art. [Selection tests](../tests/Nuvio.Tests/Artwork/LandscapeArtworkTests.cs) cover priority, duplicate URLs and limiting derived requests to public Metahub paths.
- **Continue Watching.** The instrumented native view exercised the hover state, 1.045 scale and transparent item background. Invoking Next moved the viewport from 0 to 506.67 effective pixels. Previous returned to 0. The arrows hid on exit. Test code invoked these handlers directly. A physical pointer check remains open.
- **Search.** The test began with five saved titles and an enabled Cinemeta manifest with no catalog rows. Searching for “Planet Earth” returned results outside the library on first launch and again after restart. Some provider image paths returned HTTP 404. Those titles retained the standard placeholder. Actual results depend on the enabled providers.
- **Tracking.** In a separate run the three action labels were present in UI Automation and visibly dark on white across all 12 profile palettes. Opening Simkl changed the label to Close Simkl. This check used no provider account.

## Home navigation and wheel routing

The self-contained x64 preview at `3c30c4e` ran on an isolated Windows desktop at 150% display scaling. The Guest fixture used a violet profile accent, eight sample entries and public artwork. No test titles ship with the app.

- **Featured title.** At a 1920 × 1080 outer window size, the reference series displayed its logo, genre, runtime, year range, series status, IMDb score and white View Details action. Selecting a title without images restored its text heading. Returning restored the first logo. The native caption is 48 logical pixels high, so the navigation sits 18 logical pixels lower than in the Kotlin reference.
- **Navigation.** The [native checks](../tests/PlayerControls.Native/HomeView.NavigationChecks.cs) exercise English and Arabic, keyboard focus, the Appearance picker and switching back from a compact window. The top bar measured 200 × 48 logical pixels at 1268 logical pixels of window width. The expanded width was 456. Guest used an initial in the avatar slot.
- **Wheel direction.** With the pointer coordinates over the first Continue Watching card, the previous preview moved the shelf 13.26% on one vertical wheel tick. In the new preview, the same message moved the page 46.94% and left the shelf at zero. A horizontal wheel message then moved the shelf to 11.08% without changing the page position. Reversing the vertical tick brought the page back to the top and retained the shelf position. The percentages describe UI Automation scroll extents for this fixture. The check used window-targeted wheel messages. Physical touchpad and touchscreen gestures remain unverified.
