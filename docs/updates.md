# Windows release feed

## Check for a Windows build

Open **Profile → Check for updates**. The installed version and release channel appear above the manual check. The initial channel is **All releases**. **Stable** excludes previews. **Beta** includes eligible stable builds. The channel and the optional launch check are device preferences.

**Check when I open Nuvio** is off initially. With it enabled, the first open profile starts one check per process. An available release shows a banner above Home, a dot on the profile button and the version in the menu. Choose **Update** to start the download or the information icon to read the notes. The close button and **Later** dismiss just that tag. A manual check can bring it back. The preview does not schedule a background task, post a Windows toast or send profile data to the feed.

Choose **Download** to stage the matching x64 MSI. Choose **Install** separately to close Nuvio and open Windows Installer. Closing the dialog instead discards the download. Isolated test profiles cannot install updates. If a check fails, the current release remains usable.

## WinUI acceptance

Run the [native test executable](player-controls.md#repeatable-checks) with `--check-updates` and `--check-updates-rtl`. Read `player-checks.txt` after each run. Both English and Arabic passed fifteen checks at `ad4b2ff`. A [synthetic release](../tests/PlayerControls.Native/UpdatesDialog.Checks.cs) appeared in the real Home profile menu with a badge and an accessible version. Dismissal removed all three. Refusing a preferences write restored the previous channel. Switching to Stable excluded the beta. Closing the confirmation discarded the verified download. These UI Automation checks did not exercise speech output from Narrator.

The [original banner](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/commonMain/kotlin/com/nuvio/app/features/updater/AppUpdaterBanner.kt#L193-L299) sets a 68-unit minimum height, 16-unit side insets, a 24-unit cloud and 40-unit actions. [WinUI](../src/Nuvio.Desktop/Home/HomeView.xaml) uses those dimensions, the existing typefaces and the 180 ms fade when Windows allows motion. It reserves space above the feed. The size moves to the dialog when the label has less than 220 logical pixels. Progress and install confirmation use a native modal dialog. The full expansion and dismissal animation differs from Compose.

The control host rendered the same synthetic release at 150% scaling in [English](reference/stage6/banner-en.png), [compact English](reference/stage6/narrow-en.png) and [compact Arabic](reference/stage6/narrow-rtl.png). The test window has system chrome. The release uses the app title bar. The check confirmed placement, size and action routing. A pixel comparison with a live Kotlin release notice is still outstanding.

## Deployment status

**A public feed and a signed two-version rehearsal are still required before rollout.** On 27 December 2026 the source repository `yilmazcabuk/nuvio-winui` was private. An anonymous request to its releases endpoint returned HTTP 404. The authenticated release list was empty. The preview reports an unavailable feed in this case. A failed check never means that the installation is up to date.

The [Kotlin updater](https://github.com/yilmazcabuk/nuvio-desktop/blob/ad7db437e6bbc6d7416398f92fd6b36b89af4b23/composeApp/src/desktopMain/kotlin/com/nuvio/app/features/updater/AppUpdaterPlatform.desktop.kt) queries `NuvioMedia/NuvioDesktop`. Plan a direct first MSI upgrade from the supported Kotlin build. A WinUI binary cannot change the address embedded in an already installed Kotlin client.

## Choose the distribution repository

Keep source private by using a separate, publicly readable GitHub repository for signed binaries. Set [NuvioUpdateRepository](../packaging/ClientConfiguration.targets) to its exact `owner/repository` name when publishing **both** the first WinUI client and each successor. Use the canonical spelling from its public asset URLs. The owner and repository name are public assembly metadata. Keep any publishing credentials on the release system.

The following example expects an approved public repository in the environment and checks it without credentials. Run the [locked restore and build](../README.md#build-on-windows-x64) first. Choose a fresh publish folder for each version.

```powershell
$feed = $env:NUVIO_PUBLIC_RELEASE_REPOSITORY
if ($feed -cnotmatch '\A[a-zA-Z0-9][a-zA-Z0-9-]{0,38}/[a-zA-Z0-9][a-zA-Z0-9_.-]{0,99}\z') {
    throw 'Set NUVIO_PUBLIC_RELEASE_REPOSITORY to the public owner/repository pair.'
}
curl.exe --disable --fail --silent --show-error --output NUL --user-agent Nuvio-WinUI "https://api.github.com/repos/$feed/releases?per_page=100"
if ($LASTEXITCODE) { throw 'The feed is not readable anonymously.' }
$version = '0.1.45-beta'
dotnet publish src/Nuvio.Desktop/Nuvio.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore `
    -p:DebugType=None -p:NuvioReleaseVersion=$version -p:NuvioUpdateRepository=$feed -o "artifacts/publish-$version"
if ($LASTEXITCODE) { throw 'Client publish failed.' }
```

Sign the launcher before building the [Windows MSI](windows-installer.md). Pass the same `-p:NuvioReleaseVersion=$version` to WiX and point `PublishDirectory` at that signed publish folder. Verify the packaged image and sign the finished MSI. The [Windows installer adapter](../src/Nuvio.Windows/Updates/WindowsUpdateInstaller.cs) checks the exact signer certificate shared by the running executable and the new MSI, plus product, manufacturer, UpgradeCode and numeric version. A certificate change requires a separately verified migration path. An unsigned preview cannot complete this handoff.

Place each final MSI alone in its own release directory. Generate the checksum **after** signing. Re-signing changes the bytes.

```powershell
$msi = (Resolve-Path "packaging/bin/Release/Nuvio-Windows-x64-$version.msi").Path
dotnet run --project tests/InstallerImage -c Release -- --checksum $msi
if ($LASTEXITCODE) { throw 'Manifest creation failed.' }
dotnet run --project tests/InstallerImage -c Release -- --verify-checksum $msi
if ($LASTEXITCODE) { throw 'Manifest verification failed.' }
```

For example, release tag `0.1.46-beta` or `v0.1.46-beta` must have the uploaded assets `Nuvio-Windows-x64-0.1.46-beta.msi` and `SHA256SUMS.txt`. The manifest contains a 64-character SHA-256 hex digest, two spaces, the exact MSI basename and a newline. A draft is invisible to the updater. Attach both assets before publishing. A CI artifact alone cannot service installed clients.

## Selection and handoff

The [release policy](../src/Nuvio.Domain/Updates/DesktopUpdate.cs) requires both the three numeric version fields and the Windows Installer version to increase. Major zero maps to one for MSI compatibility. For example, `0.1.45-beta` maps to `1.1.45`. Use `0.1.46` or higher to promote it to stable. Removing only the beta suffix would repeat the MSI version.

| Channel | Selection |
| --- | --- |
| All releases | Preserve desktop behavior by considering the first published entry only. Stop if it lacks the matching installer. |
| Beta | Consider stable and prerelease candidates in descending version order. |
| Stable | Exclude prerelease tags, flagged builds and titles marked alpha, beta, preview or RC. |

The [adapter](../src/Nuvio.Infrastructure/Updates/GitHubUpdates.cs) checks one anonymous page of up to 100 releases. It accepts exact repository and tag paths, follows asset redirects only to the allowed HTTPS GitHub asset hosts and bounds response sizes. It rejects missing or ambiguous checksum records and conflicting release digests. The MSI must match the declared size and SHA-256. A [read lock](../src/Nuvio.Infrastructure/Updates/StagedUpdate.cs) covers verification through process launch.

The [application service](../src/Nuvio.Application/Updates/UpdateService.cs) can suppress the in-app notice for a dismissed tag. A manual check can show it again. The service schedules no Windows background notifications. An explicit install request checks [Windows trust](https://learn.microsoft.com/en-us/windows/win32/api/wintrust/nf-wintrust-winverifytrust) for the current executable and MSI. They must share the same signing certificate. The [Windows adapter](../src/Nuvio.Windows/Updates/WindowsUpdateInstaller.cs) also checks the product, manufacturer, UpgradeCode and expected numeric version before draining the active profile. A certificate change requires a separately verified manual upgrade. Cancellation, failed verification, failed save or failed process launch discards the staged download. A launched installer keeps the file. A later download attempts to reclaim single-MSI staging folders older than seven days. A process launch alone does not establish successful installation.

## Verification

```powershell
dotnet test tests/Nuvio.Tests -c Release --filter 'FullyQualifiedName~Updates|FullyQualifiedName~Architecture'
```

[Automated cases](../tests/Nuvio.Tests/Updates/) use local fixtures for mirror selection, channel rules, suppressed notices, HTTP failures, redirects, checksum mismatches, interrupted downloads, file locking, concurrent confirmation, failed writes and failed handoff. The mirror test uses a synthetic HTTP handler. It makes no public release.

Run the [offline preflight](../tests/InstallerImage/OfflineUpdate.cs) against the MSI and its adjacent `SHA256SUMS.txt`. It streams both files through the production updater using a local HTTP test double. It requires the release to upgrade `0.1.44-beta`, checks that Windows can read the verified MSI under the updater's lock, rejects the old product version and confirms that writes fail. The downloaded copy must disappear on disposal.

```powershell
dotnet restore tests/InstallerImage --locked-mode
if ($LASTEXITCODE) { throw 'Installer check restore failed.' }
dotnet run --project tests/InstallerImage -c Release --no-restore -- --preflight $msi
if ($LASTEXITCODE) { throw 'Offline preflight failed.' }
```

On 27 December 2026 this check passed with the unsigned 154,914,816-byte `0.1.45-beta` image (SHA-256 prefix `5bc29e04f998f3eb`). The test stops before signature verification and process launch. The [signed installer checks](windows-installer.md) remain required.

For release acceptance use a disposable Windows system. Verify the direct first upgrade, then check from that installed client against the chosen anonymous feed. Confirm the next signed build installs, keeps pending edits and starts offline. Repeat with a bad checksum and a cancelled installer. Verify the prior version still launches. Record both revisions, versions, signatures, file hashes, recovery behavior and the result of a final uninstall. Keep the previous installer available until these checks pass.
