# Player performance checks

The [timing probe](../tests/PlaybackProbe/WinUI/TimingApp.cs) runs the normal WinUI player with one muted local file. The [source cycle probe](../tests/PlaybackProbe/SourceCycles.cs) alternates two local formats using the production Flyleaf adapter. Neither opens an account or contacts a provider. The probes use separate build outputs because the timing executable replaces the normal app entry point.

## Reproduce on Windows

Use PowerShell 7, the repository's .NET SDK and FFmpeg with 10-bit libx265, AAC and FFV1 encoders. The [fixture generator](../tests/PlaybackProbe/New-PlayerFixtures.ps1) creates approximately 2.1 GB in an empty directory. The default is `artifacts/player-fixtures`. Pass `-FFmpeg` with an executable path if needed. On subsequent runs reuse the same files.

~~~powershell
./tests/PlaybackProbe/New-PlayerFixtures.ps1
$fixtures = (Resolve-Path artifacts/player-fixtures).Path
dotnet build tests/PlaybackProbe -c Release --artifacts-path artifacts/source-cycles -p:RestoreLockedMode=true
if ($LASTEXITCODE) { throw 'Source cycle build failed.' }
& ./artifacts/source-cycles/bin/PlaybackProbe/release/PlaybackProbe.exe --source-cycles $fixtures 64
if ($LASTEXITCODE) { throw 'Source cycle check failed.' }
~~~

The first input is an eight-second moving 3840 × 2160 test pattern at 60 fps with HEVC Main 10, BT.2020 primaries, PQ transfer and HDR10 mastering metadata. The second is 960 × 540 FFV1 at 30 fps to exercise a software decoder. Each cycle waits for paused readiness and advances half a second before closing. On the first hardware-capable input, playback must also advance with hardware disabled, then resume after hardware is restored. Check the mode shown in each row. A machine without hardware support reports the toggle check as unavailable.

Run the fullscreen test in a dedicated Windows session. The longer fixture loops the video track 24 times and adds a continuous silent AAC track. This avoids audio padding at each join. Keep the window in front and avoid changing monitors or minimizing during the sample.

~~~powershell
$target = (Resolve-Path tests/PlaybackProbe/WinUI/Timing.targets).Path
dotnet build src/Nuvio.Desktop -c Release --artifacts-path artifacts/native-player-timing `
    -p:RestoreLockedMode=true -p:CustomAfterMicrosoftCommonTargets="$target"
if ($LASTEXITCODE) { throw 'Timing build failed.' }
$folder = (Resolve-Path artifacts/native-player-timing/bin/Nuvio.Desktop/release_win-x64).Path
$clip = (Resolve-Path artifacts/player-fixtures/pq192.mp4).Path
$probe = Start-Process "$folder/Nuvio.Desktop.exe" -WindowStyle Hidden -Wait -PassThru `
    -ArgumentList @('--check-dxgi', ('"' + $clip + '"'), '180', '--fullscreen', '--frame-stats')
if ($probe.ExitCode) { throw 'Timing check failed.' }
Get-Content "$folder/dxgi-timing.txt"
~~~

The optional trailing `--frame-stats` enables Flyleaf's UI polling and compositor statistics only in the probe process. The displayed and dropped counters update periodically and can lag the last sampled frame. When there is no usable counter sample, the probe reports it as unavailable. The existing [DXGI sampling method](display-timing.md#reading-the-numbers) also records intervals between consecutive compositor presentations and CPU frame misses. These measurements answer different questions. Do not add the miss and drop counts or treat polling gaps as drops.

## Measurements on 31 December 2026

Windows 11 Pro build 26300, RTX 4080 Laptop GPU, driver 32.0.16.2101, 2560 × 1600 at 240 Hz. The fullscreen run used an isolated Windows desktop with hardware decoding. FFmpeg reported 81.5 Mbit/s for the PQ file. The output swap chain stayed in SDR. This exercises HDR input and conversion on a scaled surface. Color accuracy, HDR monitor output, physical frame delivery and device loss remain unverified.

### Fullscreen playback

The updated timing executable used Nuvio.Desktop.dll with SHA-256 prefix `f65982a85f977796` and a 192-second input with SHA-256 prefix `63a3ddf6b7eac6ef`. The first 30 seconds overlapped the independent source cycle check. The follow-up used the same build and file after the cycle check finished.

| Sample | DWM displayed / dropped | CPU misses | DXGI median / p95 / maximum | CPU / wall seconds | Peak working set | Close |
| --- | ---: | ---: | ---: | ---: | ---: | ---: |
| 180 s | 10,751 / 2 | 1 | 16.67 / 20.84 / 49.99 ms | 27.41 / 180.06 | 351 MiB | 100 ms |
| 20 s follow-up | 1,185 / 1 | 0 | 16.67 / 20.83 / 25.00 ms | 3.59 / 20.06 | 349 MiB | 107 ms |

The sustained run yielded 10,630 valid adjacent presentation intervals, 52 batches and zero invalid pairs. Flyleaf reported zero CPU misses through 61 seconds and one from the 91-second sample onward. Handles declined from 1,914 at one second to 1,840 at three minutes. Working set moved from 349 to 347 MiB. No players remained registered after close. The runs measure stability under the observed conditions and do not establish a speedup.

### Source changes

All 64 opens completed. All 32 HEVC opens used hardware decoding, and all 32 FFV1 opens used software. The HEVC decoder switched to software and back with the playback clock advancing in both modes. Every close left zero players registered. The 95th percentile was 396.5 ms to paused readiness and 124.7 ms to dispose. Initial startup took 3.79 s including engine initialization. The process used 63.25 CPU seconds over 63.19 wall seconds, excluding the idle period.

The process held 598 handles at the first close, 774 at the last and 770 after 12 seconds idle. Working set peaked at 625 MiB and reached 113 MiB after idle. No forced collection ran. The last 12 closes held 771–774 handles. This short plateau does not rule out longer-term retention. The test exercises media lifetimes across sources. Use the application tests for watch-history and source-selection behavior.

An additional six opens checked the player diagnostics against the fixture dimensions, frame rate, decoder selection and swap chain output. Flyleaf sometimes reported zero width and height at initial paused readiness. All six passed when measured after playback advanced and the renderer published its dimensions.
