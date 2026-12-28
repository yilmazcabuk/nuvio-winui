# Subtitle timing

Open **Subs → Timing** with a primary text subtitle selected. In short windows, use the clock in the subtitle header. The delay buttons move captions by 100 or 500 ms. A positive delay displays them later. The center reset button restores zero. Choose **Secondary** to adjust the second line independently. Auto-sync is available on the primary line.

**Find timing** compares the selected subtitle with up to four embedded text tracks. Pick one reference explicitly to restrict the search. **Automatic** can also compare against speech when the reference is missing, conflicts with another track or has a weak match. **Speech** skips the reference pass. Select **Install** to verify and copy the bundled Silero V5 weights to this profile. **Remove** deletes the installed copy. Installation, decoding and comparison run locally. No audio, caption text or model request goes to a server.

The panel shows a proposed absolute delay and its evidence. The percentage describes how closely dialogue onsets matched in this sample. It is not a probability of correctness. **Apply timing** confirms the change. An ambiguous result, cancellation or change within 100 ms of the current delay leaves playback unchanged. Closing the panel cancels pending analysis. Changes to the source, track or audio delay invalidate the proposal.

![WinUI sync panel comparing synthetic speech](reference/stage5/subtitle-sync.png)

## Optional monitoring

After installing the model, choose **Start speech sync while playing** to allow automatic delay changes on the currently selected track. The player reads the subtitle once, samples audio as playback advances and checks again after roughly two minutes of active playback. Only one analysis can be in flight. The monitor requires a score of at least 80% and waits for the player to report the new delay before confirming it. Two consecutive weak samples after a confirmed match restore the original delay. Five minutes of active playback without a reliable match produces one suggestion to adjust manually. Paused or stalled playback does not count.

**Stop speech sync** keeps the current delay. Manual timing changes, a different audio or subtitle track, starting a one-off comparison, model removal or closing the player stop the monitor. Each video starts with monitoring off.

![Speech monitoring after confirming the synthetic track](reference/stage5/speech-monitor-active.png)

## Limits

- Select a local video and a local text subtitle, either embedded or external. FFmpeg reads a separate file handle with file-only protocols. Network paths, image subtitles and audio from external tracks are outside this workflow. External subtitle files must fit within 8 MiB. The decoder limits text to 8,388,608 UTF-16 code units per read and 20,000 cues per track.
- The matcher filters common music and stage directions. It checks offsets within 60 seconds. It requires at least four embedded matches or five speech matches spanning at least half of a sample that covers six seconds or more. Near-tied, conflicting timelines are discarded.
- Speech analysis samples up to two minutes around the current position, downmixes to 16 kHz mono and includes the player’s current audio delay. It detects speech boundaries without transcribing words. Try a dialogue scene if an action sequence or a different edit produces no reliable match.
- For embedded comparisons spanning at least 90 seconds, the matcher also checks common 23.976, 24 and 25 fps rate differences. Applying a rate correction loads a new plain-text SRT under the profile’s `alignment` directory. Original files stay unchanged. Formatting and drawing instructions are omitted. Temporary copies are removed on orderly player or profile close. A crash or a locked file can leave a copy behind.

## Verification

Run `dotnet test tests/Nuvio.Tests/Nuvio.Tests.csproj -c Release --filter FullyQualifiedName~Alignment` from the checkout on Windows x64. The [fixture](../tests/Nuvio.Tests/Alignment/Fixtures/dialogue.mkv) contains a locally synthesized English phrase, “The sky is blue”, repeated seven times using the Windows David voice. Its mono PCM and reference captions start at 2.2, 4.7, 8.8, 11, 14.5, 19.8 and 22.7 seconds. A second caption track starts 1.2 seconds earlier. No personal media or external service is required.

A disposable WinUI test host rendered the actual panel at 100%, 150% and 200% process-local scale. It used a simulated playback control, real FFmpeg decoding and real Silero inference. The embedded comparison recovered +1,200 ms. Speech produced +1,332 ms, with all seven utterances matched. The host verified install, apply and removal. A separate run opened the panel through the player’s subtitle menu, started the monitor, observed the automatic +1,332 ms correction, stopped monitoring and removed the model. This exercise did not measure natural dialogue accuracy or GPU playback timing.

The Kotlin references are [selected-subtitle sync](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/autosync/SyncSelectedSubtitle.kt), [audio monitoring](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/application/src/commonMain/kotlin/com/nuvio/app/features/audiosync/MonitorAudioSync.kt) and [Silero inference](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/domain/src/commonMain/kotlin/com/nuvio/app/features/audiosync/SileroVad.kt). The [model notice](../src/Nuvio.Media/Alignment/Assets/audio_sync_NOTICE.md) accompanies the bundled weights.
