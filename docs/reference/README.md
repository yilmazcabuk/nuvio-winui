# WinUI screenshots and test fixtures

## Refresh the screenshots

Run these commands from the repository root in a Windows desktop session.

```powershell
./tools/Show-DesignSystem.ps1 -Check
./tools/Show-DesignSystem.ps1 -Screens
```

The first command exercises the [design system](../design-system.md) and saves the gallery next to the native test executable. The second renders production views with offline sample data at desktop and compact widths. Review the images in `artifacts/native-player-checks-design/bin/Nuvio.Desktop/release_win-x64/design-screens` against the [interaction checks](../design-checks.md) and replace only the corresponding examples linked from the documentation. Keep screenshots free of account information, provider URLs and local paths.

### Reproduce the Continue Watching fixture

After [publishing](../../README.md#build-on-windows-x64), use PowerShell 7 from the repository root. This seeds a fresh catalog sandbox. Scroll to **Continue Watching** on Home. The four landscape badges should read **1h 10m left**, **41m left**, **1h 26m left** and **48m left**. Open **Settings → Home → Continue Watching**, choose **Wide** or **Poster**, then select **Save**. Check that all four titles keep their order and progress. For the settings capture choose **Poster**, **Separate Upcoming Row** and **Details for Upcoming Only**. Scroll until the Continue Watching heading is at the top of the page.

```powershell
$catalog = (Resolve-Path tests/VisualFixtures).Path
$previous = $env:NUVIO_TEST_PROFILE
try {
    $env:NUVIO_TEST_PROFILE = [guid]::NewGuid().ToString('N')
    $profileRoot = Join-Path ([Environment]::GetFolderPath("LocalApplicationData")) "Nuvio.WinUI/Preview/Sandboxes/$env:NUVIO_TEST_PROFILE"
    foreach ($part in 'Catalog', 'Guest', $catalog) {
        $key = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($part))
        $profileRoot = Join-Path $profileRoot ([Convert]::ToHexString($key))
    }
    New-Item -ItemType Directory -Path $profileRoot -ErrorAction Stop | Out-Null
    $items = Get-Content "$catalog/films.json" -Raw | ConvertFrom-Json
    $rows = 0..3 | ForEach-Object {
        $item = $items.metas[$_]
        @{
            Session = @{ ProfileId = 1; ParentMetaId = $item.id; VideoId = $item.id; Title = $item.name; IsCatalog = $true }
            ProgressKey = $item.id
            LastPositionMs = @(1480000, 3230000, 501000, 2780000)[$_]
            DurationMs = 5700000
            LastUpdatedEpochMs = 1800000000000 - $_
            IsCompleted = $false
        }
    }
    ConvertTo-Json -InputObject $rows -Depth 7 | Set-Content "$profileRoot/playback-1.json"
    # Optional. Remove the next two lines to skip the one-time launch prompt.
    $target = @{ ContentId = $items.metas[0].id; Season = $null; Episode = $null }
    @{ ProfileId = 1; IsCatalog = $true; Identity = $target } | ConvertTo-Json -Depth 6 -AsArray | Set-Content "$profileRoot/resume-1.json"
    & ./artifacts/win-x64/Nuvio.Desktop.exe --catalog $catalog
} finally {
    $env:NUVIO_TEST_PROFILE = $previous
}
```

## Kotlin reference setup

The [cross-release checks](../cross-release.md) and [recovery procedure](../legacy-recovery.md) use the original Windows release. The source revisions below identify the desktop assets, core behavior and catalog artwork used for comparison.

| Source | Revision |
| --- | --- |
| nuvio-desktop | `ad7db437e6bbc6d7416398f92fd6b36b89af4b23` |
| nuvio-core | `8bcee0ebf853a96df26ca6d71bb57fb09e8ef782` |
| nuvio-api | `1d6b9d1f94fb75a673167765e3caf52d2ce46edd` |

The comparison used the x64 release app image in `composeApp/build/compose/binaries/main-release/app/Nuvio`. The matching local release artifact is `Nuvio-Windows-x64-0.1.44-beta.msi` (MSI version 1.1.44), SHA-256 `989D797DCEFA76A451BEE5B74E93022DF531EA5BA70C237EA2206475C9E9E9B4`. Keep this binary outside the repository.
