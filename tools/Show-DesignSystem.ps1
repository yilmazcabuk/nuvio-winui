# Build the isolated WinUI host. No gallery page or test commands ship in the client.
[CmdletBinding()]
param([switch] $Check)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src/Nuvio.Desktop'
$target = Join-Path $root 'tests/PlayerControls.Native/Controls.targets'
$build = Join-Path $root 'artifacts/native-player-checks-design'
$bin = Join-Path $build 'bin/Nuvio.Desktop/release_win-x64'
$application = Join-Path $bin 'Nuvio.Desktop.exe'

dotnet build $project -c Release --artifacts-path $build -p:RestoreLockedMode=true "-p:CustomAfterMicrosoftCommonTargets=$target"
if ($LASTEXITCODE) { throw 'Design system build failed.' }

if ($Check) {
    $run = Start-Process -FilePath $application -ArgumentList '--check-design-system' -WindowStyle Hidden -Wait -PassThru
    Get-Content -LiteralPath (Join-Path $bin 'player-checks.txt')
    if ($run.ExitCode) { throw 'Design system check failed.' }
    Get-Item -LiteralPath (Join-Path $bin 'design-system.png')
} else {
    & $application --design-system
}
