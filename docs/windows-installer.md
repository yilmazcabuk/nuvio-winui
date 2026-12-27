# Windows preview installer

The [WiX 5.0.2 project](../packaging/Nuvio.wixproj) packages every file from an already verified x64 publish folder. Use a fresh publish directory and omit debugging symbols during publish if they should stay out of the release. The installer contains all cabinets. No Java installation, runtime script or second installer is required.

## Build and inspect

Run the following in PowerShell from the checkout on Windows. The pinned NuGet SDK supplies WiX. The administrative image command extracts the files without installing, updating or registering the product on this computer.

```powershell
$publish = (Resolve-Path artifacts/stage5-x64).Path
dotnet run --file tools/VerifyPublish.cs -- $publish
if ($LASTEXITCODE) { throw 'Verify the source publish before packaging.' }

dotnet build packaging/Nuvio.wixproj -c Release -t:Rebuild -p:PublishDirectory="$publish"
if ($LASTEXITCODE) { throw 'WiX build failed.' }
$msi = (Resolve-Path packaging/bin/Release/Nuvio-Windows-x64-0.1.45-beta.msi).Path
dotnet run --project tests/InstallerImage -c Release -- $msi
if ($LASTEXITCODE) { throw 'MSI authoring checks failed.' }

$folder = Join-Path 'artifacts' ('admin-' + [guid]::NewGuid().ToString('N'))
$target = (New-Item -ItemType Directory -Path $folder).FullName
$arguments = @('/a', ('"' + $msi + '"'), '/qn', ('TARGETDIR="' + $target + '"'))
$job = Start-Process msiexec.exe -WindowStyle Hidden -PassThru -Wait -ArgumentList $arguments
if ($job.ExitCode) { throw 'Administrative extraction failed.' }
$image = Join-Path $target 'PFiles64/Nuvio'
dotnet run --file tools/VerifyPublish.cs -- $publish $image
if ($LASTEXITCODE) { throw 'Payload verification failed.' }
```

[InstallerImage](../tests/InstallerImage/) reads MSI tables in read-only mode. It checks product identity, upgrade detection, removal order, packaging, shortcut targets and quoted activation commands. The separate [publish verifier](../tools/VerifyPublish.cs) checks runtime components, required views, media libraries and matching file hashes.

The [build task](../packaging/NormalizeInstallerLanguages.cs) sets a neutral value only for specific language metadata rejected by Windows Installer. The two multilingual WinUI DLLs exceed the 20-character File.Language column. Six MUI resources use language IDs rejected by the validator. Three private JetBrains Sans fonts have no language value. The task changes MSI metadata before ICE validation. It leaves the actual files, resource subdirectories and font registration untouched. Keep ICE validation enabled.

## Identity and activation

| Item | Packaged value |
| --- | --- |
| Product and manufacturer | Nuvio, Nuvio Media |
| Scope | Machine-wide, x64 |
| Old MSI → preview | 1.1.44 → 1.1.45 |
| UpgradeCode | `395990ee-9b8a-3548-922c-e7a23a495b8d` |
| Directory | `Program Files\Nuvio` |
| Shortcuts | Desktop `Nuvio.lnk`, Start menu `Nuvio\Nuvio.lnk` |
| Handler | `nuvio://` opens the installed desktop executable |
| Optional association | Windows Default Apps offers Nuvio for `stremio://` without overwriting the Stremio registration |

The old installer removes its installation tree. Major upgrade removal is scheduled inside the rollback transaction after initialization and before copying replacement files. Profile data remains outside that directory. See [Windows integration](windows-integration.md) for activation ownership.

## Evidence and outstanding checks

A Windows x64 test compared the metadata against the [pinned 1.1.44 installer](reference/README.md). The preview build passed WiX validation with zero warnings or errors. The read-only MSI inspection passed. An administrative extraction returned exit code zero. The 907 files in that particular preview input matched the extracted tree by count and SHA-256. Recheck the final publish because code, translations and component licenses continue to change the payload.

An administrative extraction does not exercise the install sequence. Clean installation, live upgrade, rollback with pending user edits, repairs, actual shell activation and uninstall still require a disposable Windows machine. Signing, update routing and distribution remain separate release decisions.
