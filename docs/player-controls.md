# Native player controls

The [WinUI player](../src/Nuvio.Desktop/Player/PlayerView.xaml) uses the app’s split controls. The title and episode number sit above the picture, opposite Watch Together and picture in picture. In a room, conversation and microphone controls take the title’s place. The window caption provides Back in a regular window. The player supplies its own back arrow when the caption is hidden.

The timeline shows elapsed time on the left and remaining time on the right. Select the remaining time to switch to total duration. A small playhead follows playback. Chapter boundaries appear as breaks in the rail when the source supplies them. Hovering or scrubbing adds a separate preview marker.

Below the timeline, three [control groups](../src/Nuvio.Desktop/Design/Surfaces.xaml) separate volume, playback and tools. Play stays centered between the ten-second jumps as tools appear or disappear. The side groups mirror for right-to-left languages. The timeline and jump buttons keep chronological order. In smaller windows, the volume slider and optional tools move into **Video settings**.

[Player input and timing](../src/Nuvio.Application/Player/Controls/) accept elapsed milliseconds independently of WinUI, rendering and the chosen decoder. The [native surface](../src/Nuvio.Desktop/Player/VideoSurface.cs) presents below the controls. The UI checks playback status at 40 ms intervals while active and slows to 250 ms on an idle pause.

## Using the player

| Input | Behavior |
| --- | --- |
| Space, K or tap | Toggle playback. A first touch over hidden controls reveals them. A tap waits for the Windows double-click interval so a double-click can toggle fullscreen without changing playback. Hold Space or the video for 220 ms to play at 2×. Release or leave the player to restore speed. Watch parties manage their own rates. |
| J/L or left/right | Seek ten seconds. Hold Shift for one second. Number keys seek to tenths. The timeline, jumps and chapters require a seekable source with a known duration. Seek announcements use the position confirmed by the player. |
| Wheel, M, up/down | The wheel changes volume unless over the timeline or held with Shift, where it seeks five seconds. Menus keep their own scroll input. M toggles mute. Up and down adjust volume. Global shortcuts and the wheel stop increasing at 100%. Focus the volume slider to use all four arrows across its full 0–150% range. |
| F, F11, P, Escape | Toggle fullscreen or picture in picture. Escape dismisses menus, unlocks controls or restores the presenter before leaving. |
| A, C, I, Home | Open audio, subtitles or playback information. Home jumps to the beginning from the video or timeline. These shortcuts stay out of chat and menus. |
| Controller | Shoulders jump. A plays or pauses on the video. Y toggles fullscreen. X opens subtitles and View opens audio. Menu opens settings. B goes back. Native controls handle directional focus and activation. |
| Video settings | Choose speed, crop, hardware decoding where exposed, reduced motion, the pause title and hold behavior. Compact layouts keep actions in this menu. |
| Subtitles and audio | Select embedded tracks or local files and adjust each delay independently. In a narrow window, open **Video settings** to reach both menus. |

### Playback and recovery

Switching sources for the same title or episode preserves the confirmed position, pause state, volume and mute. This also works after the 90% watched threshold. A new episode has its own progress. On retry, the last confirmed frame takes precedence over a requested seek. A watch party supplies its own position and pause state while audio controls stay local.

In a host-only room the guest timeline and playback buttons are disabled. Transferring control or losing the connection cancels any outstanding drag. The room shows when it is syncing, waiting for someone, buffering or reconnecting. A narrow, tall window fits the party below the video.

Hover, drag or focus the timeline to see the time and chapter. Supported local videos also show a nearby keyframe, decoded independently by Windows. The player keeps up to 12 thumbnails per view in memory. Unsupported formats and network streams retain the time and chapter. When the volume slider does not fit, use **Audio** or **Video settings** to reach the same 0–150% range.

Buffering and seeking appear after 450 ms. If video time stops without a buffering signal, the player waits for three seconds of stationary samples. After ten seconds of continued waiting, **Retry** and **Sources** appear where available. The player keeps trying until you choose a different action. **Playback information** shows the video dimensions, source frame rate, display output, effective hardware decoding and buffering count and duration. See [4K playback and source cycle measurements](player-performance.md).

### Subtitles

The WinUI player shows [track selection](reference/winui/subtitle-tracks.png), [appearance](reference/winui/subtitle-appearance.png) and [timing](reference/winui/subtitle-timing.png) in the same side panel. These captures use the native test player with sample tracks at 150% display scale.

Choose **Primary** or **Secondary** at the top of the panel. Both show the current language or **Off**. The second line lists only compatible text tracks and preserves overlapping cues. The primary menu closes after the decoder confirms the selection. If a replacement fails, the player tries to reopen the previous track and offers a retry. The secondary panel stays open.

When choosing tracks for a subsequent episode, the player checks language, track role, forced flags and titles. Commentary and accessibility tracks are identified from container flags and recognizable titles. A deliberate selection takes priority. An unlabeled commentary track without a disposition flag may still be indistinguishable from ordinary dialogue.

**Tracks** shows the source and forced flag for each track. Lists with five or more tracks include a search box for languages, codes and filenames. Use the file button to add an SRT, VTT, ASS or SSA file. For supported catalog videos, **Add-ons** looks up languages on demand. Search includes providers and release names across all pages. Opening a language with several releases shows the choices before downloading.

**Appearance** previews the font and color for the selected line. Size, placement and background apply to both. **Timing** adjusts the current line and offers [auto-sync](alignment.md) on the primary line. Short windows move these actions to the clock and typography icons in the header. Use the back arrow to return to the list or Escape to return to playback.

Video brightness persists per profile. The RTX setting applies to the current video. A saved track match takes priority over the profile language defaults when opening a title. The video renderer may retain embedded formatting on ASS and SSA. Picture-based captions have no WinUI text styling. An optional skip button requires a supplied interval or a recognized opening chapter with a following boundary within three minutes. No skip is automatic. External handoff requires an eligible local file. Provider switching, the next episode and certification text depend on the source and available metadata.

The RTX switch shows the requested setting and a separate output label reports renderer activity. Visible video, including picture in picture, keeps the display awake during playback. Minimizing or hiding the window releases the display request while background playback keeps the system awake. Pausing or stopping releases both requests.

## Repeatable checks

[Headless tests](../tests/Nuvio.Tests/PlayerControls/PlaybackInteractionTests.cs) cover the [19 reference interactions](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopTest/player-ui/controls.test.cjs), chapter boundaries and layout rules. The [native runner](../tests/PlayerControls.Native/PlayerView.Checks.cs) exercises the production XAML, buttons, visual tree, focus, sliders, automation peers, timers and source lists with a synthetic player. It dispatches decoded input to the same handlers as the app. It avoids sending system keystrokes or synthesizing operating system touch events.

From the checkout in PowerShell on Windows x64, run the following in a dedicated test session. Keep the test window focused while it runs. Switching windows can cancel a held gesture or move focus out of chat. The opt-in build replaces the entry point only in its dedicated artifacts directory. It does not open profiles or contact providers. A successful run exits with code 0 and writes `player-checks.txt` beside that executable.

```powershell
dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj --filter FullyQualifiedName~Nuvio.Tests.PlayerControls
$check = (Resolve-Path tests/PlayerControls.Native/Controls.targets).Path
dotnet build src/Nuvio.Desktop/Nuvio.Desktop.csproj -c Debug --artifacts-path artifacts/native-player-checks -p:CustomAfterMicrosoftCommonTargets="$check"
if ($LASTEXITCODE) { throw "Control check build failed" }
$folder = "artifacts/native-player-checks/bin/Nuvio.Desktop/debug_win-x64"
$run = Start-Process "$folder/Nuvio.Desktop.exe" -ArgumentList "--check-player-controls" -WindowStyle Hidden -Wait -PassThru
Get-Content "$folder/player-checks.txt"
if ($run.ExitCode) { throw "Control check failed" }
```

Use `--check-player-controls-rtl` for Arabic. Set `$env:NUVIO_CAPTURE_PARTY = '1'` before launching the test executable to save the native player, timeline preview and room captures beside the report. The unobstructed 1024 × 576 fixture is named `party-{locale}-split-player.png`. The synthetic video surface is black.

The native checks cover the separation of all three groups and the play button’s center at widths from 320 to 1440 logical pixels and heights of 338 and 660. They also exercise live thumbnails on the bundled MP4, buffer and seek deadlines, compact volume, keyboard and controller shortcuts, metadata arriving after initial readiness, subtitle rejection and retry. Run `--check-routes` in the same build to check provider changes at 92% completion, guest permissions, reconnection and episode switches. Copy each report before the next run. See the [native dialog checks](design-checks.md#repeat-the-dialog-checks) for the other layout mode in this build.

| Reference cases | WinUI observation |
| --- | --- |
| 1–6 | Track row retention, selection and removal. Timeline and modified wheel routing. Immediate reveal. Hover hold. Volume focus. Handoff availability and target label. |
| 7–12 | Space respects button and timeline focus. First touch reveals. Tab restores controls. Speed resets on release and focus loss. Menu scrolling stays local. |
| 13–17 | Reduced motion preserves ten-second skip and five-second pause and guide windows. Live system and app overrides control animations. Chapter previews follow hover, keyboard focus and scrubbing. Loading animation restarts only on changed text. |
| 18–19 | Appending sources retains the existing first row, scroll offset and panel animation. Identical episode results reappear after an empty list. |

The native fixture passed all 31 checks with `59cbd82`. The [handoff follow-up](profile-acceptance.md) at `843d76d` raised that total to 34 with successful dispatch and cancellation from playing and paused states. Explicit Reload at `0406e45` brought the count to 35. The command bypasses cached links for the displayed episode. Selecting next episode reuses the displayed results, disables automatic playback when results are empty and retains ranked fallback. Beyond the 19 reference cases it exercises controller commands and heights of 338 and 660 logical pixels at widths 767, 768, 1023, 1024, 1439 and 1440. Extra checks cover long translated action labels, restoring idle hiding when a pointer menu closes, holding the video after keyboard focus and live renderer status. Physical touch panels, controller drivers, screen readers and mixed-monitor transitions still need device checks.

## Release playback on a private desktop

A published x64 build with the dual-caption change in `5e875de` ran in disposable guest sandboxes. Its desktop assembly SHA-256 begins `14B674C5B8E2BD92`. UI Automation selected two generated SRT sidecars next to a copy of the [resume fixture](../tests/Nuvio.Tests/Fixtures/resume.mp4). Both strings appeared in separate native text elements above the timeline. The earlier renderer placed the primary line over the timeline. The [updated capture](reference/stage5/dual-subtitles.png) shows both lines clear of controls.

At 150% scale the 1920 × 1230 window had 72 × 72 physical pixel transport targets and a 1826 × 45 timeline. Fullscreen expanded to 2560 × 1600. [Picture in picture](reference/stage5/picture-in-picture.png) used 640 × 400. Both returned to 1920 × 1230. The paused picture survived lock and unlock. Two local launches found the app window by 422 and 429 ms, and a blue fixture pixel by 1186 and 1214 ms. Timings include process creation, polling and PrintWindow capture latency.

The active adapter was an NVIDIA GeForce RTX 4080 Laptop GPU with driver 32.0.16.2101 at 240 Hz. Intel UHD Graphics was also enumerated. Windows reported one active path and 8 bits per RGB channel. The display supported advanced color with that option turned off. HDR output remains unverified.

Two later Release builds with [video adjustments](../src/Nuvio.Media/Player/FlyleafPlayer.Video.cs) opened the motion sample described below. UI Automation found hardware decoding enabled, SDR output and RTX Super Resolution off. It enabled only the session-level option. On the first build (`6F00B7C747422826`), reopening the menu after 1.6 seconds showed an active renderer. With the live status update (`697BF82C286F48DE`), the open menu changed to [RTX Super Resolution · Active](reference/stage5/rtx-active.png). This label reads the renderer state independently of the request flag. No Windows or NVIDIA control panel settings changed. This check does not quantify image quality.

## Captured playback comparison

The comparison used the preserved Stage 4 preview and Stage 5 stream build on the same Windows x64 workstation. Desktop assembly SHA-256 prefixes were `E6B27EE0496B34F6` and `55FF3D24A21BCE28`. The local `motion.mp4` sample (`5B94BDB57230789B`) contained 1,800 H.264 frames at 480 × 270 over 150 seconds. Each process opened it through `--play` in a fresh disposable guest sandbox on a private desktop. All windows measured 1920 × 1230 and all six processes exited with code 0.

| Run | Preview | CPU time / wall time (ms) | CPU, one logical core | Median working set | Median handles | Captured changes / samples | Change interval p50 / p95 |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1 | Stage 4 | 1094 / 10324 | 10.60% | 230.5 MiB | 1532 | 72 / 191 | 91 / 97 ms |
| 2 | Stage 5 | 406 / 10296 | 3.94% | 236.6 MiB | 1785 | 71 / 189 | 91 / 99 ms |
| 3 | Stage 5 | 734 / 10305 | 7.12% | 235.3 MiB | 1789 | 71 / 190 | 91 / 98 ms |
| 4 | Stage 4 | 2281 / 10311 | 22.12% | 227.1 MiB | 1529 | 72 / 180 | 92 / 99 ms |
| 5 | Stage 4 | 5531 / 10301 | 53.69% | 226.4 MiB | 1528 | 72 / 189 | 91 / 101 ms |
| 6 | Stage 5 | 547 / 10310 | 5.31% | 235.1 MiB | 1792 | 70 / 181 | 91 / 99 ms |

After five seconds of warmup, each run sampled the app process 21 times about half a second apart. The median CPU share fell from 22.12% to 5.31%, with substantial variation between launches. The median working set rose by 8.2 MiB and handles by 260. The Stage 5 process ended the sampling interval within one handle of its starting count in all three launches. Investigate the higher baseline during repeat-open and shutdown checks. This short test cannot establish long-term handle stability, total process-tree cost or performance on higher-resolution material.

Only after resource sampling, a separate six-second PrintWindow loop observed 35 interior pixels per capture. A change required three pixels to move more than two levels in at least one RGB channel. The median capture interval was 31–33 ms. Both previews produced a median run p95 of 99 ms between detected changes. The 12 fps source has 72 frames per six seconds. There were 70–71 detected changes on Stage 5 and 72 on Stage 4. Sampling can miss transitions and the first observation has no predecessor. A compositor trace is needed to identify actual drops or display timing.

## Paired WinUI preview check

The [Windows 11 follow-up](stage6.md#local-verification-at-d2bbf99) compared `ad4b2ff` (A) with `d2bbf99` (B). The same 480 × 270 motion clip, 1920 × 1230 window, per-process sampling and pixel change threshold from the earlier comparison were used. All six launches used the extracted client, a fresh synthetic profile, a System32-only PATH and external HTTP routed to an unused loopback port on a private desktop. Run order was A, B, B, A, A, B.

The first attempt on A exceeded a seven-second exit limit immediately after capture. It was stopped and excluded from these matched runs. For both builds the repeat harness allowed 250 ms after the last capture, checked the main frame and close request, then timed shutdown with the same 15-second limit as the installer test. This changed harness cannot establish why the initial attempt timed out.

| Run | Build | CPU ms / elapsed ms | CPU, one core | Median RSS | Median handles | Changes / captures | Change interval p50 / p95 | Exit time |
| ---: | :---: | --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | A | 266 / 10313 | 2.58% | 249.6 MiB | 1883 | 72 / 191 | 92 / 96 ms | 218 ms |
| 2 | B | 297 / 10324 | 2.88% | 249.9 MiB | 1878 | 71 / 145 | 81 / 111 ms | 535 ms |
| 3 | B | 219 / 10315 | 2.12% | 249.2 MiB | 1870 | 71 / 177 | 91 / 100 ms | 542 ms |
| 4 | A | 188 / 10338 | 1.82% | 249.4 MiB | 1871 | 72 / 151 | 80 / 109 ms | 547 ms |
| 5 | A | 547 / 10317 | 5.30% | 249.1 MiB | 1868 | 72 / 152 | 81 / 110 ms | 555 ms |
| 6 | B | 156 / 10305 | 1.51% | 249.4 MiB | 1874 | 72 / 145 | 90 / 112 ms | 240 ms |

All six processes exited with code zero. Median CPU was 2.58% on A and 2.12% on B with overlapping samples. Both had a median working set of 249.4 MiB. The median handle count rose from 1871 to 1874. Each B run ended its resource sample with the same handle count it started with. The median p95 time between captured changes rose from 109 to 111 ms. The capture counts varied substantially. These samples do not establish a speedup or a change in actual frame delivery. See the separate [DXGI measurements](display-timing.md#sustained-fullscreen-playback).
