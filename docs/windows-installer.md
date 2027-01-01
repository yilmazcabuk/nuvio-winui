# Windows preview installer

The [WiX 5.0.2 project](../packaging/Nuvio.wixproj) packages every file from an already verified x64 publish folder. Use a fresh publish directory and omit debugging symbols during publish if they should stay out of the release. The installer contains all cabinets. No Java installation, runtime script or second installer is required.

## Version, channel and publisher

Set `NuvioReleaseVersion` in [Release.props](../packaging/Release.props) or pass it to both publish and WiX. Use three decimal components and an optional `-beta`. The package name and file version come from that value. The numeric MSI version uses the old launcher's rule of raising a zero major version to one. For example, `0.1.45-beta` produces `Nuvio-Windows-x64-0.1.45-beta.msi` with product version `1.1.45`. A stable promotion must increase the numeric product version. The promotion from `0.1.45-beta` to `0.1.45` cannot replace an installed beta.

The [updater](updates.md) uses anonymous requests and defaults to `yilmazcabuk/nuvio-winui`. To use a different public GitHub repository, set `NuvioUpdateRepository` to its `owner/repository` pair **before publishing**. The [manual CI input](../.github/workflows/windows-ci.yml) accepts the same pair. Keep this variable set during verification to cross-check the compiled metadata. Use the same release version in the GitHub tag and asset name. Flag beta releases as prereleases. The only update assets required are the MSI and `SHA256SUMS.txt`. Never embed a repository token.

## Build and inspect

Run the following in PowerShell from the checkout on Windows. The pinned NuGet SDK supplies WiX. For production, sign the launcher after publish and **before** building the MSI as described below. For preview verification, skip signing. The administrative image command extracts the files without installing, updating or registering the product on this computer.

```powershell
dotnet restore packaging/Nuvio.wixproj --locked-mode
if ($LASTEXITCODE) { throw 'WiX restore failed.' }
dotnet restore tests/InstallerImage --locked-mode
if ($LASTEXITCODE) { throw 'Installer test restore failed.' }
$publish = (Resolve-Path artifacts/win-x64).Path
dotnet run --file tools/VerifyPublish.cs -- $publish
if ($LASTEXITCODE) { throw 'Verify the source publish before packaging.' }

dotnet build packaging/Nuvio.wixproj -c Release -t:Rebuild --no-restore -p:PublishDirectory="$publish"
if ($LASTEXITCODE) { throw 'WiX build failed.' }
$msi = (Resolve-Path packaging/bin/Release/*.msi).Path
# For a production build, sign the MSI here before extracting its image.
dotnet run --project tests/InstallerImage -c Release --no-restore -- $msi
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

With an MSI path as its only argument, [InstallerImage](../tests/InstallerImage/) reads MSI tables in read-only mode. It checks product identity, upgrade detection, removal order, packaging, shortcut targets and quoted activation commands. The separate [publish verifier](../tools/VerifyPublish.cs) checks runtime components, required views, media libraries and matching file hashes.

The [build task](../packaging/NormalizeInstallerLanguages.cs) sets a neutral value only for specific language metadata rejected by Windows Installer. The two multilingual WinUI DLLs exceed the 20-character File.Language column. Six MUI resources use language IDs rejected by the validator. Three private JetBrains Sans fonts have no language value. The task changes MSI metadata before ICE validation. It leaves the actual files, resource subdirectories and font registration untouched. Keep ICE validation enabled.

The verifier reads assembly metadata without executing any code from the image. It checks the release version, update repository, optional public Discord ID and local diagnostics mode. It also rejects common private key, credential, profile export and log filenames. These checks cannot detect every secret embedded in application logic. Review the actual release inputs and build logs separately.

The publish includes the project GPL text, [attribution](../packaging/Notices/Attribution.md), Jint and Acornima notices at their source revisions, and notices selected from resolved runtime packs and locked NuGet dependencies. Before distribution, review the rights to ship the bundled fonts and provider marks. The three JetBrains Sans files have embedded copyright information. The checkout does not include a separate grant for their distribution.

## Signing and checksums

Use an approved signing machine with the Windows SDK and a provisioned Windows code-signing certificate. Set `$signTool` to the full path of the SDK's `signtool.exe`, `$thumbprint` to the certificate identifier, and `$timestamp` to the provider's HTTPS RFC 3161 timestamp endpoint. The [signing tool](../tools/SignRelease.cs) signs a temporary copy using SHA-256 for the file and timestamp, then calls [SignTool verification](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool). Any warning or failure stops replacement.

Run this command twice at the points indicated above. For the first run set `$file` to `Join-Path $publish Nuvio.Desktop.exe`. For the second run use `$msi`.

```powershell
dotnet run --file tools/SignRelease.cs -- $signTool $file $thumbprint $timestamp
if ($LASTEXITCODE) { throw 'Signing failed.' }
```

After extraction and the byte comparison, generate the manifest in a directory containing exactly one MSI. The [runtime verifier](../src/Nuvio.Windows/Updates/WindowsUpdateInstaller.cs) checks the actual MSI identity. The signed path requires a trusted matching signer on both files. Repeat the check with the launcher from the previous supported WinUI release to confirm the installed client can accept this update. A certificate change needs an explicit migration plan.

```powershell
dotnet run --project tests/InstallerImage -c Release --no-build -- --signed "$image/Nuvio.Desktop.exe" $msi
if ($LASTEXITCODE) { throw 'Incompatible signature or MSI identity.' }
dotnet run --project tests/InstallerImage -c Release --no-build -- --verify-checksum $msi
if ($LASTEXITCODE) { throw 'Invalid update checksum.' }
```

For unsigned test builds only, use `--checksum $msi` in place of `--signed ...`. The manifest contains a single lowercase SHA-256, two spaces, the case-sensitive MSI basename and a line feed. Regenerate it after any change to the package. The CI artifact is for preview tests only. Neither tool publishes a release.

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

## Non-installing rehearsal

The [preflight](../tests/InstallerImage/Program.cs) checks the manifest, candidate tables, optional archived Kotlin SHA-256, synthetic pending Kotlin preferences and encrypted native edits. It prepares a rollback transform and replays it against a private copy of the candidate database. The transform stages [InstallExecute](https://learn.microsoft.com/en-us/windows/win32/msi/installexecute-action) before an intentional [type 19 failure](https://learn.microsoft.com/en-us/windows/win32/msi/custom-action-type-19) inside the MSI transaction. The release MSI never contains the injected failure.

```powershell
# Point $legacy to the archived 0.1.44-beta MSI. Omit that argument for candidate-only verification.
dotnet run --project tests/InstallerImage -c Release --no-build -- --preflight $msi $legacy
if ($LASTEXITCODE) { throw 'Rehearsal preparation failed.' }
dotnet publish tests/InstallerImage -c Release --no-restore -r win-x64 --self-contained true -o artifacts/installer-check
if ($LASTEXITCODE) { throw 'Rehearsal tool publish failed.' }
```

Before installation, run the [offline helper check](offline-helpers.md) against the extracted client. The [activation and recovery probes](activation-recovery.md) use temporary Guest profiles on private Windows desktops. They leave the machine-wide product in place.

## Actual installation on disposable systems

The [CI job](../.github/workflows/windows-ci.yml) uses a GitHub-hosted Windows runner to test a failing transaction, clean install, repair after removing a DLL and uninstall. It compares all installed files with the administrative image and checks the product registration, shortcut paths, protocol commands and synthetic profile data. Manual dispatch also builds a disposable successor by incrementing the numeric build number in both the app and WiX. The [hosted rehearsal](../tests/InstallerImage/Rehearsal.cs) forces a late failure during upgrade, verifies recovery of the previous product, installs the successor and checks its uninstall. Only interactive workers launch the registered protocol classes and run the [offline playback probe](windows-integration.md#offline-playback-from-the-image). The successor stays on the runner. The archived Kotlin installer stays local.

For the full exercise, use a fresh Windows x64 virtual machine with a clean profile, no developer tools, no installed Nuvio product and no prior app registrations. Save a VM snapshot. Copy in the entire self-contained `installer-check` directory, the [archived recovery installer](reference/README.md#kotlin-reference-setup), and two approved WinUI MSIs with increasing product versions. Each WinUI MSI needs its own directory and matching `SHA256SUMS.txt`. Disconnect the network. In an elevated, interactive PowerShell session on that disposable machine, set the three path variables and run the following command.

```powershell
$env:NUVIO_DISPOSABLE_VM = $env:COMPUTERNAME
& ./installer-check/InstallerImage.exe --disposable-vm $legacy $candidate $update
if ($LASTEXITCODE) { throw 'Preserve the VM logs and investigate before rollout.' }
```

The [rehearsal](../tests/InstallerImage/Rehearsal.cs) runs all clean-install checks, installs the pinned Kotlin version, forces a failed upgrade, compares the restored product registration and every recovered file, then upgrades twice. At each step it checks hashes of synthetic Kotlin pending changes and a Windows-protected WinUI queue containing an addition, a removal and a cursor. The [activation probe](../tests/InstallerImage/Activation.cs) asks Windows Shell to launch each registered class, confirms the installed app loads the bundled runtime and XAML library, then checks a second link restores the minimized owner. It uses the optional Stremio class explicitly to preserve Windows default choices. It then closes the application. The last step uninstalls the product.

Keep the printed temporary log directory in the VM for diagnosis. Record the exact client revisions, machine, results, any untested device behavior and whether rollback restored the original installer state. Restore or discard the VM after testing. The machine-name check is an explicit operator opt-in. It does not itself prove virtualization.

The second MSI above exercises installer sequencing. Also use a separate connected, disposable desktop to check the update feed end to end. Start from the matching signed WinUI candidate, open the release indicator, cancel once, then accept the verified update and check pending edits on restart. Capture evidence for both notification channels, invalid checksums, failed handoff and recovery. Keep the old installer available until both migration and feed exercises pass.

## Evidence and outstanding checks

These runs used synthetic profiles and unsigned previews. They document installer behavior at the listed revisions. Repeat the checks on each release candidate.

[Windows CI at `0bce7f5`](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52121114441) rolled back an intentional failure, installed the preview, repaired a removed assembly and uninstalled it. All 966 files matched the administrative image before and after repair.

[Windows CI at `ee63d85`](https://github.com/yilmazcabuk/nuvio-winui/actions/runs/52123400915) ran on 27 December 2026 from a clean Git LFS checkout on Windows Server 2025. Locked restore, the Release build, all 1,036 tests, the self-contained x64 publish and both MSI inspections passed. The [manual workflow](../.github/workflows/windows-ci.yml) built a disposable successor from the same sources with a higher version. Neither package was released.

| [Installed rehearsal](../tests/InstallerImage/Rehearsal.cs) | Result |
| --- | --- |
| Force a late failure before commit | Windows Installer returned the expected 1603 with the injected error in the log. No product, shortcut, installation directory or owned handler remained. |
| Install `0.1.45-beta` and repair a removed assembly | Product 1.1.45 was registered once. All 966 files matched the administrative image by path and SHA-256 after each operation. |
| Launch the installed client | Both registered protocol classes opened cold, delivered a second link and restored the minimized window. The [silent local clip](../tests/Nuvio.Tests/Fixtures/resume.mp4) advanced from 13,500 to 17,250 ms across two launches. |
| Fail the upgrade to 1.1.46 | The injected failure returned 1603. Windows recovered the previous product registration, shortcuts, protocol commands and all 966 original files. |
| Install the disposable `0.1.46-beta` successor | Only 1.1.46 was registered. All 966 files matched the successor. Both protocol classes passed again. Playback advanced from 13,000 to 16,750 ms across two launches. |
| Remove the successor | Uninstall returned zero. Installation files and owned registrations were absent. No third-party Stremio command changed. |

Each operation checked pending Kotlin edits and a Windows-protected WinUI addition, removal and cursor. The [Shell probe](../tests/InstallerImage/Activation.cs) selected each class explicitly and preserved system defaults. The [playback probe](../tests/InstallerImage/InstalledPlayback.cs) checked the installed CLR, WinUI and FFmpeg modules and required a clean shutdown. It restricted PATH to System32 and pointed HTTP proxies at an unused loopback port. The hosted machine still had developer tools and a network connection.

A separate clean build at `ad4b2ff` on Windows 11 Pro build 26300 produced a 154,935,296-byte unsigned 1.1.45 MSI. The verifier found 123 required files including 24 views. All 966 extracted files matched the 460,429,448-byte publish tree. The [offline updater](../tests/InstallerImage/OfflineUpdate.cs) verified the MSI and checksum, locked the download against changes and removed the staged copy on disposal. The pinned recovery MSI hash matched, the rollback transform replayed and the protected edit queue decrypted. All six private Shell launches passed. Playback reached 14,750 ms at the first timer checkpoint, 15,000 ms at exit and 19,250 ms after relaunch. Both processes exited and the sandbox was removed.

The [remaining release checks](roadmap.md) include the [Kotlin recovery image](legacy-recovery.md) on a disconnected disposable desktop and an end-to-end [signed feed upgrade](updates.md#verification) on a separate connected system.
