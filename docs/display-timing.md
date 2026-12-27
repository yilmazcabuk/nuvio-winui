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

Use the [Stage 5 synthetic H.264 test pattern](stage5.md#performance-and-lifetime) and a 3840 × 2160 60 fps H.264 clip with silent AAC. The test filenames were `av5.mp4` and `uhd-s6.mp4`, with SHA-256 prefixes `37db1d9cbb85bb6f` and `34f28a9280e7d280`. Keep fixtures local. Use a dedicated Windows test session with the display configuration recorded. The opt-in target replaces only the test build's entry point.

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
