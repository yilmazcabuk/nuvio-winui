# Stage 5 · Flyleaf and Windows

The x64 **0.1.45-beta preview** was built from `59cbd82`. The WinUI controls and playback engine run in the same C# client. The separately deployed API and original Kotlin checkout are unchanged. No paid membership or feature gate is involved.

Use the [unpackaged app](../README.md#build-on-windows-x64) alongside the old release. **Running the full MSI replaces the installed Nuvio product.** Testing used the [Windows Installer administrative image](windows-installer.md) so that the existing machine-wide 1.1.44 installation remained intact.

## Evidence by area

| Area | Implementation | Reproduction and observed behavior |
| --- | --- | --- |
| Engine | `ae0a61c`, `7970ede`, `4a536c9` | [Flyleaf tests](../tests/Nuvio.Tests/Player/FlyleafPlayerTests.cs) exercise real frames, pause, seek, replay, missing media and disposal during open. [Stream tests](../tests/Nuvio.Tests/Player/StreamPlaybackJourneyTests.cs) preserve resume even when a provider ignores range requests. |
| Native controls | `9c06b29`, `ba06305`, `59cbd82` | [All 35 native checks](player-controls.md#repeatable-checks) passed, including all 19 reference interactions. The test host uses WinUI buttons and input handlers with deterministic media state. It covers compact layouts, focus restoration, partial lists and translated labels. |
| Preferences | `57bbaf8`, `421c62a`, `5bd5938` | [Player preferences](../src/Nuvio.Application/Player/EditPlaybackPreferences.cs) distinguish absent, disabled and selected tracks. Real playback reopened the forced caption, audio, both delays and brightness. Corrupt or inaccessible local state falls back to transient changes. |
| Primary and secondary captions | `5e875de` | [Both text layers](reference/stage5/dual-subtitles.png) clear the controls. Local SRT, ASS, SSA and WebVTT sidecars are discovered by filename. WinUI positions plain text. LibAss preserves authored ASS positions. Secondary embedded text extraction and automatic timing use local files. Image-only subtitles cannot be retimed as text. |
| Subtitle timing | `e579308`, `b87ce16`, `43f29b0` | [Alignment tests](../tests/Nuvio.Tests/Alignment/AlignmentTests.cs) and [panel capture](reference/stage5/subtitle-sync.png) cover offset, frame-rate change, manual adjustment and low-confidence refusal. The embedded sample recovered +1,200 ms. |
| Speech | `62acb27`, `1950665`, `5dcb8e5` | [Workflow tests](../tests/Nuvio.Tests/Alignment/WorkflowTests.cs) cover installation, cancellation, invalidation and removal. The [opt-in monitor](reference/stage5/speech-monitor-active.png) recovered +1,332 ms on seven synthetic utterances. [Silero runs locally](alignment.md) and detects voice activity without identifying words. |
| Trailers | `fe11253`, `0f647fb`, `8629569`, `ce2353c` | [Frame-size and lifecycle tests](../tests/Nuvio.Tests/Player/TrailerTests.cs) check a 1080p ceiling, immediate first size, 120 ms resize delay and main-player preemption. Hover waits 850 ms and respects reduced motion. The [Details preview](reference/stage5/trailer.png) paused with the original backdrop gradients and created no history. Direct media plays in the app. YouTube-only metadata offers an explicit browser action. |
| Episode navigation | `dc79f96`, `0c221ac`, `9a2fc23`, `59cbd82` | [Source checks](../tests/Nuvio.Tests/Streams/StreamSourcesTests.cs) cover season boundaries, late provider results and ambiguous numbers. Manual selection stays on that source. Automatic selection can advance on startup failure. Switching keeps the current presenter and saves the outgoing checkpoint first. |
| Windows | `c1c78c9`, `27fa932`, `677b361`, `93c49d1` | [Activation, shortcuts, local diagnostics, display wake and optional Discord](windows-integration.md) include denial and cancellation tests. An isolated second launch restored the minimized owner while its seek value advanced. A separate legacy listener received a sanitized link. The Windows adapter from the final MSI image acquired and released both native execution-state flags on a dedicated test thread. |
| Languages | `4ca5944`, `3dac3aa`, `2782ac4` | [Typed resources](localization.md) cover 30 locale sets, 203 labels or formats and two plural families. [Validation](../tests/Nuvio.Tests/Localization/UiStringsTests.cs) checks placeholders, fallback and region mapping. Windows-only strings without translations remain in English. |
| Packaging | `4fdeff1`, `7fece5d`, `994975f` | [WiX](../packaging/Nuvio.wixproj) builds one x64 MSI. [Package inspection](../tests/InstallerImage/Program.cs) checks identity, upgrade order, shortcuts, protocols and cabinets. [Payload validation](../tools/VerifyPublish.cs) verifies native inputs and compares every installed file. |

## Architecture and native dependencies

[Domain](../src/Nuvio.Domain/Playback/) owns history identity and selection rules. [Application](../src/Nuvio.Application/Playback/) coordinates resume, final checkpoints, handoff eligibility and the player lifetime. [Media](../src/Nuvio.Media/Player/) owns the Flyleaf dispatcher, FFmpeg, cancellation and swap-chain references. [WinUI](../src/Nuvio.Desktop/Player/VideoSurface.cs) attaches the chain below the XAML overlays and reports display changes. [Architecture tests](../tests/Nuvio.Tests/Architecture/DependencyTests.cs) disallow platform access from the core.

Flyleaf starts on the first media operation. Its dependency on the .NET Windows Desktop runtime includes WPF and Windows Forms assemblies. All Nuvio screens and controls use WinUI 3. Production video presentation skips the CPU frame-copy path. The [headless snapshot adapter](../src/Nuvio.Media/Player/FlyleafPlayer.Snapshot.cs) uses a version-specific Flyleaf decoder method to include the ASS overlay in captured frames. Recheck that method and the diagnostic probe on dependency upgrades.

The release includes [Flyleaf, FFmpeg and rendering notices](../native/win-x64/FFmpeg/NOTICE.md), LibAss dependency licenses and the [speech model notice](../src/Nuvio.Media/Alignment/Assets/audio_sync_NOTICE.md). Seven x64 FFmpeg DLLs are pinned by SHA-256. Use Git LFS when checking out the repository. The previous runtime, its native binary and its production hash check are removed.

## Build and playback observations

A separate checkout on Windows x64 build 26300 passed Git LFS checks, locked restore, Release build with zero warnings, **934 tests with no skips**, and 103 required-file checks including 23 compiled views and 29 satellite assemblies. The default resource set is embedded in the application layer. All 937 files in the [administrative MSI image](windows-installer.md) matched the publish directory byte for byte. The 154,812,416-byte MSI expanded to 459,115,138 bytes of application files. The local unsigned build has SHA-256 `C0A94094968BD73D9CD4228A2EC04FB91289B27519E2722084C245FF33D67A46`. Rebuilding can change the MSI's package identity and hash.

The test process also ran with the JDK removed from PATH and Java environment variables cleared. All 93 selected checks passed, including [independent script interpreters](../tests/Nuvio.Tests/Plugins/PluginTests.cs), [a real loopback torrent transfer](../tests/Nuvio.Tests/Torrents/TorrentTests.cs), alignment and playback. This machine has a JDK installed. A fresh system without a JDK remains a release check.

```powershell
dotnet test tests/Nuvio.Tests -c Release --no-build --filter 'FullyQualifiedName~Nuvio.Tests.Torrents|FullyQualifiedName~Nuvio.Tests.Scrapers|FullyQualifiedName~Nuvio.Tests.Alignment|FullyQualifiedName~Nuvio.Tests.Player.'
```

### Matched player frame

The captures use the same generated 12 fps color pattern at frame 44, 3.667 seconds, a 1920 × 1230 window and 150% scaling. Compare the title, progress bar, transport row and gradients. The new menu buttons occupy previously empty space. Focus rings depend on the last input. Color conversion and text rasterization differ. The comparison is visual and has no pixel-exact threshold.

| Stage 4 preview | MSI image with Flyleaf |
| --- | --- |
| ![Previous player](reference/stage5/previous-player.png) | ![Flyleaf player](reference/stage5/flyleaf-player.png) |

A private Windows desktop ran the administrative image at `994975f` with fresh profile IDs. It paused and sought local video, found both text captions, and retained a non-black picture in fullscreen, picture in picture, lock, unlock and return. A [synthetic party](reference/stage5/party-host.png) opened over video, changed host permissions, ended and signed out. A [range-enabled loopback add-on](reference/stage5/stream-fallback.png) returned a 404 for the top-ranked source. The next source played, the chooser reopened and the checkpoint stored no URL. Two episodes wrote distinct progress keys. The trace exposed a second lookup when starting the following episode. The final revision consumes the ranked menu options directly. The rebuilt administrative image at `59cbd82` made one request each for episodes 1 and 2 and saved separate 3,916 ms and 3,750 ms checkpoints. A second run switched to the manually selected backup and saved 7,750 ms on the same movie. Both exited cleanly.

## Performance and lifetime

The [matched WinUI comparison](player-controls.md#captured-playback-comparison) used three launches per version. Median process CPU over the playback sample fell from 22.12% to 5.31% of one logical core. Median resident memory rose from 227.1 to 235.3 MiB. Median handles rose from 1,529 to 1,789. Both runs had a median p95 captured change interval of 99 ms. These figures describe the low-resolution test clip on this machine.

A separate headless comparison requested opaque 1280 × 720 frames for two seconds after seeking to 65 seconds. It used the same 150-second pattern, one first open and three warm opens. Copying a frame from the GPU for every sample is substantially more expensive than native presentation. Keep that path off the UI thread.

| Metric | Stage 4 | Flyleaf |
| --- | ---: | ---: |
| First copied frame, first run | 343 ms | 554 ms |
| First copied frame, warm range | 166–198 ms | 227–325 ms |
| Seek until position and frame were available | 29–31 ms | 8–16 ms |
| Dispose | 28–48 ms | 59–137 ms |
| Process CPU including setup and teardown | 234–1,047 ms | 734–3,750 ms |
| Working set | 116–151 MiB | 185–225 MiB |
| Frame reads per sample | 24–25 | 24–25 |

Reproduce the [lifetime probe](../tests/PlaybackProbe/Program.cs) with an encoder available on the test machine. The application has no encoder command-line dependency.

```powershell
ffmpeg -f lavfi -i 'testsrc2=size=1280x720:rate=30:duration=12' -f lavfi -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=12' -c:v libx264 -preset veryfast -crf 24 -pix_fmt yuv420p -c:a aac artifacts/av5.mp4
dotnet run --project tests/PlaybackProbe -c Release -- artifacts/av5.mp4 96
```

A 96-cycle run had zero registered players after every close. At each eight-cycle diagnostic collection, no earlier adapter or engine remained reachable. Handles after cycles 8, 40, 72, 80, 88 and 96 were 704, 784, 827, 826, 826 and 833. Events, thread handles and completion ports accounted for most of the increase. Working set fell to 134 MiB after a 12-second final idle interval. The extended local diagnostic included engine weak references and handle-type sampling. The [longer follow-up](#uhd-playback-and-windows-follow-up) also records engine reachability.

Over six seconds of the 30 fps synthetic clip, Flyleaf reported zero CPU frame misses, 180 DXGI presents and 150 sampled timestamp steps after the first second with median and p95 of 33.3 ms. The estimated audio queue head led the current video timestamp by 53.3 ms at the median and 66.7 ms at absolute p95 across 250 observations. Device latency and audible lip sync require a physical measurement. DXGI counters updated in batches, so these observations cannot establish display cadence or GPU drops.

## UHD playback and Windows follow-up

The extended [lifetime probe](../tests/PlaybackProbe/Program.cs) at `b109e12` completed 256 opens of a 16-second 3840 × 2160 H.264 clip with silent AAC. It played the first sample for six seconds and each subsequent cycle for 250 ms. The first ready signal took 3,297 ms. At cycles 64, 128, 192 and 256 there were 821, 839, 837 and 850 handles. After the idle interval the process retained 848 handles and 141 MiB of its 486 MiB peak working set. Total elapsed time was 201.5 seconds. No earlier adapter or engine remained reachable at any eight-cycle collection. The final player registry was empty. The handle count still merits a longer session.

```powershell
ffmpeg -f lavfi -i 'testsrc2=size=3840x2160:rate=60:duration=16' -f lavfi -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=16' -c:v libx264 -threads 6 -preset veryfast -crf 23 -pix_fmt yuv420p -c:a aac artifacts/uhd-s6.mp4
dotnet run --project tests/PlaybackProbe -c Release -- artifacts/uhd-s6.mp4 256
```

The first sample had zero CPU frame misses and a 60 ms p95 absolute difference between the estimated audio queue head and the video clock. A separate [attached WinUI probe](display-timing.md) measured median refresh intervals of 33.33 ms at 720p30 and 16.67 ms at 2160p60. One of three UHD runs included a 54.16 ms interval and two CPU misses. Neither experiment measured audible lip sync or the physical panel.

The [Windows runner](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52121114441) at `0bce7f5` passed 1,021 tests, including streamed resume and selection with no audio output. The [Windows checks](windows-integration.md) cover the Explorer icon, wake requests and private Shell activation. [Profile and handoff checks](profile-acceptance.md) verify PIN re-entry, cancelled launches and the ownership of late playback results.

## Renderer lifetime and fullscreen follow-up

The adapter serializes Flyleaf player registration and native teardown because both touch a process-wide registry. Open, frame rendering, playback and seek commands remain independent. Cancellation callbacks are retired before the corresponding decoder is released. The [concurrent playback test](../tests/Nuvio.Tests/Player/ConcurrentPlaybackTests.cs) decodes three local movies in parallel. It closes two during seeks, issues a duplicate close and requires the third to advance and seek before final shutdown. Ten consecutive local runs passed, including the final empty-registry check. This covers one failure mode. The cause of the earlier native D3D11 crash remains unconfirmed.

Two [three-minute fullscreen runs](display-timing.md#sustained-fullscreen-playback) exercised the actual WinUI panel and hardware-decoded UHD60 on the 240 Hz SDR system. Median DXGI intervals were 16.67 ms in both runs. The uniform-timestamp source recorded a 16.67 ms p95, one Flyleaf CPU frame miss and an 87 ms shutdown. The [recovery test](activation-recovery.md) also verifies that an interrupted Guest can resume after stale IPC is replaced.

## Localized controls

At `41a72ac`, the [native runner](player-controls.md#repeatable-checks) passed all 40 player checks in English and again in Arabic. The [visual checks](design-checks.md) cover narrow and wide transport, secondary captions, appearance and video settings with synthetic playback. The [extracted preview](stage6.md#local-verification-at-41a72ac) separately exercised Flyleaf resume with the real decoder.

## Remaining release checks

- The active RTX 4080 Laptop GPU reported hardware decode and [RTX Super Resolution active](reference/stage5/rtx-active.png). The one active display was 8-bit SDR. A 10-bit HEVC PQ sample played with [SDR output](reference/stage5/sdr-output.png). Verify true HDR, visual enhancement quality, compositor timing and monitor changes with appropriate hardware.
- The [external handoff rules](../tests/Nuvio.Tests/Player/ExternalPlaybackTests.cs) allow local video only. The enabled command was invoked, but the Windows chooser did not surface on the isolated desktop. Verify successful selection and cancellation on an interactive desktop. No player association changed.
- Verify physical touch, gamepad, screen reader, mixed-DPI movement, tray input, a real sleep interval, live Discord, default protocol routing and the remaining right-to-left layouts. Synthetic events and local service fixtures cover only the paths documented above.
- Follow [installer verification](windows-installer.md) for installed builds, migration, signing and update routing. Repeat sustained UHD testing on the intended physical displays, including audio and HDR.
