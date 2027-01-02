# Native player controls

The [WinUI player](../src/Nuvio.Desktop/Player/PlayerView.xaml) uses the app’s split controls. The title and episode number sit above the picture, opposite Watch Together and picture in picture. In a room, conversation and microphone controls take the title’s place. The window caption provides Back in a regular window. The player supplies its own back arrow when the caption is hidden.

The timeline shows elapsed time on the left and remaining time on the right. Select the remaining time to switch to total duration. A small playhead follows playback. Chapter boundaries appear as breaks in the rail when the source supplies them. Hovering or scrubbing adds a separate preview marker.

Below the timeline, three [control groups](../src/Nuvio.Desktop/Design/Surfaces.xaml) separate volume, playback and tools. Play stays centered between the ten-second jumps as tools appear or disappear. The side groups mirror for right-to-left languages. The timeline and jump buttons keep chronological order. In smaller windows, the volume slider and optional tools move into **Video settings**.

[Player input and timing](../src/Nuvio.Application/Player/Controls/) accept elapsed milliseconds independently of WinUI, rendering and the chosen decoder. The [native surface](../src/Nuvio.Desktop/Player/VideoSurface.cs) presents below the controls. The UI checks playback status at 40 ms intervals while active and slows to 250 ms on an idle pause.

## Customize playback

Open **Settings → Playback** to edit the current profile. The preview reflects the draft. Save it before opening a video.

- **Player controls** offers floating groups, a unified toolbar and minimal controls. Move a tool up to prioritize it on narrower screens. Hidden tools remain available in Video settings. The controls can stay visible or hide after 1–10 seconds. The default is 3.5 seconds.
- **Playback and next episode** sets separate jump lengths and a hold speed from 1.5× to 3×. For episodes with a known successor, choose manual playback, automatic playback or a countdown of 1–30 seconds. During the countdown choose Play now, pick a source, or cancel. Automatic playback uses the existing ranked stream selection. Watch parties keep manual control.
- **Skip marked intros** shows a button by default. Choose automatic to jump once per video when a labeled opening chapter has a known end. Choose disabled to hide the button. In a party the automatic option shows a button for viewers with playback control.
- **Timeline and previews** controls thickness, color, chapter markers and the size of local video thumbnails. Hiding markers leaves chapter navigation available.
- **Keyboard shortcuts** lets you assign letters to nine actions. Assigning a letter already in use swaps the two bindings. Space, F11, arrow and number keys remain available. The table below shows the defaults.
- **Subtitle presets** saves up to three named styles. Choose a slot and edit its name, font, size, primary and secondary colors, background and placement. The active preset applies to new videos. Use **Video settings → Subtitle presets** to switch for the current video.

Open **Video settings → Sleep timer** while watching to stop playback after 5–120 minutes, or after 1–6 episodes when another episode is available outside a party. An episode limit includes the current episode and continues automatically until that limit. Choose Off to cancel. Leaving playback clears the timer.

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

## Check the published player

Run the [published application](../README.md#build-on-windows-x64) in a disposable guest profile. The native controls host uses simulated playback for several checks. Use the actual decoder for these cases.

1. Put two SRT sidecars beside a copy of the [resume fixture](../tests/Nuvio.Tests/Fixtures/resume.mp4) and select one for each caption line. Verify that the [two lines](reference/stage5/dual-subtitles.png) stay clear of the timeline at different window sizes.
2. Switch to fullscreen, return, then repeat with [picture in picture](reference/stage5/picture-in-picture.png). Check that the original bounds and paused picture survive each transition and that locking and unlocking preserves playback state.
3. Play a moving clip and inspect [video settings](../src/Nuvio.Media/Player/FlyleafPlayer.Video.cs). On supported hardware, enable RTX Super Resolution for the session. The open menu should show [the active renderer state](reference/stage5/rtx-active.png). Verify output quality and HDR separately on a compatible display.

The linked images document earlier decoder tests. Use the [Split Controls gallery](design-system.md) for current styling. For repeatable measurements, see [player performance](player-performance.md) and [display timing](display-timing.md).
