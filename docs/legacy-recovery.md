# Kotlin recovery baseline

**The packaged playback components resumed an offline clip in a fresh JVM.** The complete Kotlin desktop journey remains open. This rehearsal used a disposable guest in a temporary directory on Windows x64 on 27 December 2026. It did not install the old app, open a real profile or start an API session.

## Recovery image

The separate, local-only copy is at `%LOCALAPPDATA%\Nuvio-Recovery\0.1.44-beta\Nuvio-Windows-x64-0.1.44-beta.msi` on the verification machine. Its 183,726,936 bytes have SHA-256 `989D797DCEFA76A451BEE5B74E93022DF531EA5BA70C237EA2206475C9E9E9B4`. The [installer probe](../tests/InstallerImage/Package.cs) pins this [Kotlin release](reference/README.md#kotlin-reference-setup) to product version `1.1.44` and ProductCode `{F595C415-A8BB-3A4F-834C-C56C447EEC44}`. Keep the recovery binary outside source control and distribution artifacts.

The harness read the original release image at `composeApp/build/compose/binaries/main-release/app/Nuvio/app` from the Kotlin checkout. It compared all 146 application JARs to the read-only MSI file and hash tables using `MsiGetFileHashW`. All matched. The DLL extracted into the isolated player cache matched the embedded `native/windows/libmpv-2.dll` by SHA-256. The WinUI package has no dependency on this test runtime.

## Offline playback and restart

The input was the [150-second synthetic blue clip](../tests/Nuvio.Tests/Fixtures/resume.mp4), SHA-256 `3EBF116085E62CC055C7C5F4E56AE5A1F77038C3018098AB56A3C53B0CD3F223`. The same fixture drives the [WinUI restart test](../tests/Nuvio.Tests/Player/LocalPlaybackJourneyTests.cs).

| Observation | First process | Fresh process |
| --- | ---: | ---: |
| Slot 1 saved position before opening | Empty | 62,000 ms |
| First paused media position | 0 ms | 62,000 ms |
| Position after playing and pausing | 62,000 ms after a seek | 62,750 ms without a seek |
| Rendered frames observed on the software surface | 4 | 4 |
| Center pixel at 160 × 90, ARGB | `#FF2155AA` | `#FF2155AA` |
| Slot 2 progress | Empty | Empty |

A temporary Java harness invoked the original Kotlin classes directly. The two JVMs used the same synthetic slot and scratch directory. The harness supplied the glue between the following steps.

1. Start with an empty environment apart from Windows and JDK runtime settings. Redirect `APPDATA`, `LOCALAPPDATA`, user home, JVM and native temporary paths, caches and `MPV_HOME` under the scratch directory. Verify the actual Kotlin storage and cache roots before opening media. Use the packaged Skiko library with software rendering.
2. Use the [packaged libmpv binding](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/features/trailer/desktop/LibMpv.kt) with null audio and video outputs to measure the media clock. Disable configuration, scripts and player-managed resume. Open the local file paused, play for at least 550 ms, seek to 61.75 seconds and pause after reaching 62 seconds.
3. Pass the observed position and duration to [progressAt](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/PlaybackSession.kt) with profile 1, movie ID `fixture-movie` and video ID `fixture-video-1`. Confirm it is resumable. Encode with `WatchProgressCodec` and persist using [WatchProgressStorage](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressStorage.kt). The guest directory contained only `nuvio_watch_progress.properties`.
4. Start the second JVM. Reload the single saved entry, [resolve the matching video](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/watchprogress/WatchProgressIdentity.kt) and verify an unrelated ID has no match. Feed `resolveResumePosition` to the native start option. Read the first paused position before allowing playback to advance.
5. In each process, independently start the original [Kotlin software video surface](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/features/trailer/desktop/NativeMpvSurfacePlayer.kt) muted at that process's opening position. Observe advancing frame ticks and sample the center pixel. The blue image confirms rendering. Only the media clock establishes the resume position.

## Remaining baseline check

The software surface normally plays inline trailers. The main Windows player creates [WebView2 and shader cache directories](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/native/windows/player_bridge.cpp#L497-L524) using the Windows known-folder API. Redirecting environment variables alone cannot isolate those writes. On a disposable Windows system, install the pinned MSI, play an offline download in the full Kotlin app, close it, restart offline and verify the same guest resumes while another profile stays empty. Record the UI, position and shutdown result for the [remaining release checks](roadmap.md).
