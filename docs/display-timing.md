# WinUI playback timing

The [attached probe](../tests/PlaybackProbe/WinUI/TimingApp.cs) uses the production [player controls](../src/Nuvio.Desktop/Player/PlayerView.xaml), video panel and Flyleaf adapter. The test entry point opens one muted local clip in a fresh window. It skips sign-in, profiles and providers. A worker samples only this swap chain. No system-wide event trace, driver change or administrator access is involved.

## Observations on 27 December 2026

Windows 11 Pro build 26300, NVIDIA GeForce RTX 4080 Laptop GPU, driver 32.0.16.2101, one active 2560 × 1600 display at 240 Hz. All six runs used hardware decoding and SDR output in a 1920 × 1117 window on an isolated Windows desktop. Runs alternated the two clips. The UHD source was scaled to the player window. The Release test executable used the probe in `faa8a4d`. Its `Nuvio.Desktop.dll` SHA-256 began `2f6f7280e04a5bff`.

| Source and run | Adjacent pairs / present count span | Batches | Median | p95 | Longest sampled pair | CPU misses |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 720p30 · 1 | 148 / 150 | 1 | 33.33 ms | 37.50 ms | 41.72 ms | 0 |
| 720p30 · 2 | 126 / 150 | 10 | 33.33 ms | 37.56 ms | 41.68 ms | 0 |
| 720p30 · 3 | 150 / 150 | 0 | 33.33 ms | 37.56 ms | 41.74 ms | 0 |
| 2160p60 · 1 | 300 / 300 | 0 | 16.67 ms | 16.67 ms | 20.83 ms | 0 |
| 2160p60 · 2 | 290 / 298 | 4 | 16.67 ms | 20.83 ms | 54.16 ms | 2 |
| 2160p60 · 3 | 300 / 300 | 0 | 16.67 ms | 16.67 ms | 20.83 ms | 0 |

The second UHD run had one adjacent pair separated by 13 refreshes. Flyleaf reported two CPU frame misses during that run. Neither repeated in the third run. These short samples cannot identify the cause. Keep sustained UHD playback on the acceptance list.

### Reading the numbers

The [sampler](../tests/PlaybackProbe/DxgiTrace.cs) polls every four milliseconds from one to six seconds of video time on these fixtures. It records changes in [DXGI frame statistics](https://learn.microsoft.com/en-us/windows/win32/api/dxgi/ns-dxgi-dxgi_frame_statistics). Each accepted pair has consecutive `PresentCount` values, advancing refresh counts and increasing performance counter timestamps. Both endpoints must have `SyncRefreshCount == PresentRefreshCount` so the scheduler timestamp refers to the presentation refresh. Times come from `SyncQPCTime`. The p95 uses nearest rank. The CPU miss count is Flyleaf's accumulated counter through the end of sampling.

A counter jump of two or more is one batch. It can indicate an observation gap. The interval summary excludes those gaps. All attached runs had zero invalid refresh pairs. The [headless lifetime probe](../tests/PlaybackProbe/Program.cs) collected only five adjacent pairs at 720p30 and 19 at 2160p60 in separate runs. Attaching the swap chain to a WinUI panel materially improved coverage.

These are per-chain compositor observations. The isolated desktop cannot establish physical panel cadence, total GPU frame loss, audible lip sync or HDR behavior. Repeat on the target display during fullscreen, monitor changes and extended playback before release.

## Reproduce

Generate the two SDR fixtures from the repository root in PowerShell. Use an FFmpeg executable with the libx264 and AAC encoders on the test machine. The app does not require this command-line tool. Keep the files local and use fresh output paths. The original SHA-256 prefixes were `37db1d9cbb85bb6f` for 720p30 and `34f28a9280e7d280` for 2160p60. Different encoder builds can produce different hashes.

```powershell
New-Item -ItemType Directory -Path artifacts -Force | Out-Null
ffmpeg -n -f lavfi -i 'testsrc2=size=1280x720:rate=30:duration=12' `
    -f lavfi -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=12' `
    -c:v libx264 -preset veryfast -crf 24 -pix_fmt yuv420p -c:a aac artifacts/av5.mp4
if ($LASTEXITCODE) { throw '720p fixture generation failed.' }
ffmpeg -n -f lavfi -i 'testsrc2=size=3840x2160:rate=60:duration=16' `
    -f lavfi -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=16' `
    -c:v libx264 -threads 6 -preset veryfast -crf 23 -pix_fmt yuv420p -c:a aac artifacts/uhd-s6.mp4
if ($LASTEXITCODE) { throw 'UHD fixture generation failed.' }
```

To check repeated opens and closes, run the [headless lifetime probe](../tests/PlaybackProbe/Program.cs) separately. Watch for retained players, adapter and engine references, and increasing handle counts after idle.

```powershell
dotnet run --project tests/PlaybackProbe -c Release -- artifacts/av5.mp4 96
if ($LASTEXITCODE) { throw '720p lifetime probe failed.' }
dotnet run --project tests/PlaybackProbe -c Release -- artifacts/uhd-s6.mp4 256
if ($LASTEXITCODE) { throw 'UHD lifetime probe failed.' }
```

For presentation timing, use a dedicated Windows test session and record the display configuration. The opt-in target replaces only the test build's entry point.

```powershell
$target = (Resolve-Path tests/PlaybackProbe/WinUI/Timing.targets).Path
dotnet build src/Nuvio.Desktop/Nuvio.Desktop.csproj -c Release --artifacts-path artifacts/native-player-timing `
    -p:RestoreLockedMode=true -p:CustomAfterMicrosoftCommonTargets="$target"
if ($LASTEXITCODE) { throw 'Timing build failed.' }
$folder = (Resolve-Path artifacts/native-player-timing/bin/Nuvio.Desktop/release_win-x64).Path
foreach ($run in 1..3) {
    foreach ($name in 'av5', 'uhd-s6') {
        $clip = (Resolve-Path "artifacts/$name.mp4").Path
        $child = Start-Process "$folder/Nuvio.Desktop.exe" -WindowStyle Hidden -PassThru -Wait `
            -ArgumentList @('--check-dxgi', ('"' + $clip + '"'))
        if ($child.ExitCode) { throw "Probe failed for $name" }
        Get-Content "$folder/dxgi-timing.txt" | Tee-Object "artifacts/$name-$run.txt"
    }
}
```

A zero exit code means playback reached the sampling endpoint. Check coverage in the report before interpreting any timing figure. An unavailable time is an open check.

## Sustained fullscreen playback

The extended WinUI probe at `e746bec` measured two three-minute runs on Windows 11 build 26300. The RTX 4080 Laptop GPU decoded both local 3840 × 2160 H.264 sources in hardware. The fullscreen target was 2560 × 1600 at 240 Hz in SDR on an isolated desktop. Both sources carried silent AAC. Each sample starts at one second of playback. The probe reports aggregate process CPU time, including the sampler, rather than GPU utilization.

| Source | Consecutive pairs | Batches | Median / p95 / max interval | CPU misses | CPU / wall seconds | Handles at 1s → 180s | Close |
| --- | ---: | ---: | --- | ---: | --- | --- | ---: |
| Repeated video with original audio | 10,712 | 7 | 16.67 / 20.83 / 41.67 ms | 0 | 19.72 / 180.08 | 1,847 → 1,719 | 96 ms |
| Uniform video timestamps with continuous audio | 10,727 | 6 | 16.67 / 16.67 / 33.33 ms | 1 | 20.48 / 180.07 | 1,851 → 1,717 | 87 ms |

Both runs recorded zero invalid refresh pairs, a 307 MiB peak working set, a 277 MiB final sample and zero registered players after close. Each row is one run. These figures cannot establish a performance improvement or exclude a slow leak.

The first source had eleven long intervals at the sixteen-second joins. Its sorted video presentation timestamps advanced by 584 ticks at those joins instead of the usual 256 ticks per frame on a 15,360 Hz clock. The DXGI histogram also included eleven intervals above 35 ms. There was no frame-by-frame correlation. The second fixture keeps all 11,519 video intervals at 256 ticks. Use that fixture to avoid introducing the join gaps.

Use the [16-second UHD clip and timing build](#reproduce) above. Run the following in a dedicated test session. Use fresh filenames for each capture.

```powershell
ffmpeg -stream_loop 11 -i artifacts/uhd-s6.mp4 -map 0:v -map 0:a -c copy artifacts/uhd-sustained.mp4
ffmpeg -i artifacts/uhd-s6.mp4 -map 0:v -c:v copy artifacts/uhd-source7.mp4
ffmpeg -stream_loop 11 -i artifacts/uhd-source7.mp4 -f lavfi -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=192' `
    -map 0:v -map 1:a -c:v copy -c:a aac artifacts/uhd-even7.mp4
foreach ($name in 'uhd-sustained', 'uhd-even7') {
    $clip = (Resolve-Path "artifacts/$name.mp4").Path
    $child = Start-Process "$folder/Nuvio.Desktop.exe" -WindowStyle Hidden -PassThru -Wait `
        -ArgumentList @('--check-dxgi', ('"' + $clip + '"'), '180', '--fullscreen')
    if ($child.ExitCode) { throw "Probe failed for $name" }
    Get-Content "$folder/dxgi-timing.txt" | Tee-Object "artifacts/$name.txt"
}
```
