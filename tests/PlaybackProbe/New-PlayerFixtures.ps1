#requires -Version 7.0
# Generate synthetic media entirely offline. Use a dedicated empty directory.
param(
    [string]$FFmpeg = 'ffmpeg.exe',
    [string]$Destination = (Join-Path $PSScriptRoot '..\..\artifacts\player-fixtures')
)

$ErrorActionPreference = 'Stop'
$encoder = (Get-Command -Name $FFmpeg -CommandType Application -ErrorAction Stop | Select-Object -First 1).Source
$root = [IO.Path]::GetFullPath($Destination, (Get-Location).Path)
if ($root.StartsWith('\\') -or (Test-Path -LiteralPath $root -PathType Leaf) -or
    ((Test-Path -LiteralPath $root) -and (Get-ChildItem -LiteralPath $root -Force))) {
    throw 'Choose an empty local fixture directory.'
}
[IO.Directory]::CreateDirectory($root) | Out-Null

# Synthetic PQ test signal. These tags exercise HDR metadata handling, not color accuracy.
$parameters = 'pools=6:frame-threads=3:keyint=120:log-level=error:colorprim=bt2020:transfer=smpte2084:' +
    'colormatrix=bt2020nc:hdr10=1:repeat-headers=1:' +
    'master-display=G(13250,34500)B(7500,3000)R(34000,16000)WP(15635,16450)L(10000000,1):max-cll=1000,400'
$quiet = @('-hide_banner', '-nostdin', '-loglevel', 'error', '-n')
& $encoder @quiet -f lavfi -i 'testsrc2=size=3840x2160:rate=60:duration=8' -vf format=yuv420p10le `
    -c:v libx265 -preset ultrafast -pix_fmt yuv420p10le -tag:v hvc1 -colorspace bt2020nc `
    -color_primaries bt2020 -color_trc smpte2084 -x265-params $parameters -b:v 80M -maxrate 105M `
    -bufsize 160M -an "$root\pq8.mp4"
if ($LASTEXITCODE) { throw 'HEVC generation failed. Check that FFmpeg supports 10-bit libx265.' }

# Loop the video alone. A single silent track avoids timestamp gaps from repeated AAC padding.
& $encoder @quiet -stream_loop 23 -i "$root\pq8.mp4" -f lavfi `
    -i 'anullsrc=sample_rate=48000:channel_layout=stereo:d=192' -map 0:v:0 -map 1:a:0 `
    -c:v copy -tag:v hvc1 -c:a aac "$root\pq192.mp4"
if ($LASTEXITCODE) { throw 'Sustained playback fixture generation failed.' }

& $encoder @quiet -f lavfi -i 'testsrc2=size=960x540:rate=30:duration=8' -c:v ffv1 -an "$root\software.mkv"
if ($LASTEXITCODE) { throw 'Software decoder fixture generation failed.' }
Get-ChildItem -LiteralPath $root -File | Get-FileHash -Algorithm SHA256
