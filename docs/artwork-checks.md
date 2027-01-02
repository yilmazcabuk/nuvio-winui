# Episode artwork and launch recovery

Use the [published preview](../README.md#build-on-windows-x64) in an isolated guest workspace. The [offline fixture](reference/README.md#reproduce-the-continue-watching-fixture) covers the Continue Watching row and one-time prompt. For episode artwork and remote resume, use a loopback catalog with two fictional series and two episodes each.

## Episode thumbnails

Give Signal One a 35-second checkpoint in S1 E1. Mark S1 E1 of Signal Two complete and make S1 E2 available. Omit fallback artwork on both titles. Use the same [libpng test image](https://raw.githubusercontent.com/pnggroup/libpng/libpng16/pngtest.png) for each episode so the [cover loader](../src/Nuvio.Windows/Artwork/CoverSource.cs) receives identical input.

In **Settings → Home → Continue Watching**, select **Card**. Choose **Save** after each change and check both the in-progress card and the Next Up card.

| Setting | Expected result |
| --- | --- |
| Prefer episode thumbnails on, blur off | Both cards show the original image. |
| Blur unwatched episodes on | Both thumbnails lose fine detail. |
| Prefer episode thumbnails off | Neither card shows episode artwork. |
| Thumbnails on, blur off again | The original image returns on both cards. |

Repeat with **Wide**. Then supply portrait series posters for both titles and turn on thumbnails and blur. Check that the **Wide** row keeps both posters clear when episode titles arrive. **Card** should still show blurred episode thumbnails and **Poster** should show clear posters. Verify the saved choices after restarting.

## Resume prompt

- Close during playback, reopen the same profile and let the prompt expire after 15 seconds. On a separate run, open Settings while the prompt is visible. Neither consumed prompt should appear on the next launch.
- Disable **Resume prompt on launch** and open a profile with a pending prompt. Re-enabling the setting should leave the consumed prompt hidden.
- Accept the prompt for Signal Two and check that the source picker requests current metadata and streams for S1 E2.
- For Signal One, serve the [150-second clip](../tests/Nuvio.Tests/Fixtures/resume.mp4) with and without HTTP byte range support. Start each run at the same 35-second checkpoint.

| Server response and action | Expected checkpoint on close |
| --- | --- |
| HTTP 200 ignores the range. Close after 2.5 seconds of playback. | Keep the original 35 seconds. |
| HTTP 206 honors the range. Continue playing. | Advance past 35 seconds. |
| HTTP 206 honors the range. Rewind ten seconds and close before reaching 35 seconds. | Store the earlier, deliberately selected position. |

The [stream playback tests](../tests/Nuvio.Tests/Player/StreamPlaybackJourneyTests.cs) reproduce the server responses with Flyleaf. The [coordinator tests](../tests/Nuvio.Tests/Playback/PlaybackCoordinatorTests.cs) check that [PlaybackCoordinator](../src/Nuvio.Application/Playback/PlaybackCoordinator.cs) resumes saving progress once playback catches up after a failed seek.

## Catalog redirects

Run the [redirect tests](../tests/Nuvio.Tests/Catalog/RedirectTests.cs) before checking a live provider. These cover Cinemeta catalog redirects, Metahub artwork and the distinction between a matching public image path and a changed host, identifier or path. Keep credentials out of public test requests. The public redirect exceptions do not apply to authenticated server requests.

## Home navigation

Use the [native checks](design-checks.md#native-checks) for English and Arabic, keyboard focus, the Appearance picker and returning from compact navigation.

- Move between featured titles with and without artwork. Verify that the text heading returns and the old tint clears when artwork is missing.
- Hover over a Continue Watching card and move between cards. Check that progress and artwork stay aligned. Move forward and back with the shelf arrows. The row should return to its original position and the arrows should hide on exit.
- With the pointer above a card, scroll vertically to move the page. Scroll horizontally to move the shelf. Reversing the vertical scroll should keep the shelf position.
